using System;
using System.IO;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using NAudio.Wave;
using Vosk;

namespace NOVA_AI_Desktop
{
    // One mono PCM stream; no cloud calls. Capture is paused during inference and speech playback.
    public sealed class AudioCapture : IDisposable
    {
        private readonly object gate = new object();
        private readonly WaveInEvent mic;
        private readonly Model model;
        private readonly CancellationTokenSource cancel = new CancellationTokenSource();
        private readonly BlockingCollection<Clip> queue = new BlockingCollection<Clip>(1);
        private readonly Task worker;
        private readonly Queue<byte[]> pre = new Queue<byte[]>();
        private MemoryStream current;
        private int speechFrames, quietFrames, hotFrames, calibration;
        private double floor = 100;
        private bool busy, muted;
        private volatile bool disposed;
        private volatile bool dialogue, precise = true;
        private volatile int gainPercent = 300, sensitivity = 70;
        public event Action<double> Level;
        public event Action Processing;
        public event Action<string, string, bool> Recognized;
        public event Action<string> Error;
        public bool Dialogue { get { return dialogue; } set { dialogue = value; } }
        public bool Precise { get { return precise; } set { precise = value; } }
        public int GainPercent { get { return gainPercent; } set { gainPercent = Math.Max(100,Math.Min(800,value)); } }
        public int Sensitivity { get { return sensitivity; } set { sensitivity = Math.Max(0,Math.Min(100,value)); } }
        public static string BaseDir { get { return AppDomain.CurrentDomain.BaseDirectory; } }
        public static bool HasWhisper { get { return File.Exists(Path.Combine(BaseDir,"whisper","whisper-cli.exe")) && File.Exists(Path.Combine(BaseDir,"whisper","ggml-base.bin")); } }
        private sealed class Clip { public byte[] Data; public bool Dialogue, Precise; }
        public AudioCapture(int device)
        {
            model = new Model(Path.Combine(BaseDir,"model"));
            try {
                mic = new WaveInEvent { DeviceNumber = device, WaveFormat = new WaveFormat(16000,16,1), BufferMilliseconds = 50, NumberOfBuffers = 3 };
                mic.DataAvailable += OnAudio;
                mic.RecordingStopped += (s,e) => { if (!disposed && e.Exception != null) Error?.Invoke(e.Exception.Message); };
                worker = Task.Run((Action)Work);
            } catch { model.Dispose(); throw; }
        }
        public void Start() { mic.StartRecording(); }
        public void Pause() { lock(gate) { muted = true; ClearClip(); } }
        public void Resume() { lock(gate) { if(disposed) return; muted = false; busy = false; ClearClip(); } }
        private void ClearClip() { current?.Dispose(); current = null; pre.Clear(); speechFrames = quietFrames = hotFrames = 0; }
        private void OnAudio(object sender, WaveInEventArgs e)
        {
            try {
                lock(gate) {
                    if (disposed || muted || busy) return;
                    int count = e.BytesRecorded & ~1;
                    if (count < 2) return;
                    double sum = 0;
                    var pcm = new byte[count];
                    int gain = gainPercent;
                    for(int i=0;i<count;i+=2) {
                        short x = (short)(e.Buffer[i] | (e.Buffer[i+1]<<8));
                        sum += (double)x*x;
                        int y = Math.Max(short.MinValue,Math.Min(short.MaxValue,x*gain/100));
                        pcm[i]=(byte)(y&255); pcm[i+1]=(byte)((y>>8)&255);
                    }
                    double rms = Math.Sqrt(sum/(count/2));
                    Level?.Invoke(Math.Min(100,100*Math.Sqrt(rms*gain/100.0/32768.0)));
                    if (calibration < 12) { floor = Math.Max(15,(floor*0.8+rms*0.2)); calibration++; return; }
                    double threshold = Math.Max(17+(100-sensitivity)*1.6, floor*(1.35+(100-sensitivity)/55.0));
                    bool hot = rms >= threshold;
                    if (current == null) {
                        if(!hot) floor = Math.Max(12,floor*0.98+rms*0.02);
                        pre.Enqueue(pcm); while(pre.Count>8) pre.Dequeue();
                        hotFrames = hot ? hotFrames+1 : 0;
                        if(hotFrames>=3) {
                            current=new MemoryStream(); foreach(var frame in pre) current.Write(frame,0,frame.Length);
                            pre.Clear(); speechFrames=hotFrames; quietFrames=0;
                        }
                        return;
                    }
                    current.Write(pcm,0,pcm.Length);
                    if(hot) { speechFrames++; quietFrames=0; } else quietFrames++;
                    // 800 ms of silence, or a 12-second upper bound.
                    if(quietFrames<16 && current.Length<16000*2*12) return;
                    byte[] data = current.ToArray(); int voiced = speechFrames; ClearClip();
                    if(voiced<4) return;
                    busy=true;
                    // Snapshot the mode for this phrase, so a mode change cannot execute an old command.
                    Processing?.Invoke();
                    if(!queue.TryAdd(new Clip { Data=data, Dialogue=dialogue, Precise=precise })) busy=false;
                }
            } catch(Exception ex) { if(!disposed) Error?.Invoke(ex.Message); }
        }
        private void Work()
        {
            try {
                foreach(var clip in queue.GetConsumingEnumerable(cancel.Token)) {
                    string text="", engine="Vosk";
                    try {
                        if(clip.Dialogue && clip.Precise && HasWhisper) {
                            try { text=Whisper(clip.Data,cancel.Token); if(!string.IsNullOrWhiteSpace(text)) engine="Whisper"; }
                            catch(OperationCanceledException) { throw; }
                            catch(Exception ex) { engine="Vosk (резерв: " + ex.Message + ")"; }
                        }
                        if(string.IsNullOrWhiteSpace(text)) {
                            using(var rec=new VoskRecognizer(model,16000f)) {
                                // Result() may contain an earlier finalized segment, FinalResult() a final tail.
                                var pieces=new List<string>();
                                for(int offset=0;offset<clip.Data.Length;offset+=3200) {
                                    cancel.Token.ThrowIfCancellationRequested();
                                    int length=Math.Min(3200,clip.Data.Length-offset); var chunk=new byte[length];
                                    Buffer.BlockCopy(clip.Data,offset,chunk,0,length);
                                    if(rec.AcceptWaveform(chunk,length)) pieces.Add(JsonText(rec.Result()));
                                }
                                pieces.Add(JsonText(rec.FinalResult()));
                                text=string.Join(" ",pieces.Where(x=>!string.IsNullOrWhiteSpace(x)));
                            }
                        }
                        // In wake mode, use the light recognizer first; retry a short missed phrase with Whisper.
                        string wakeRest;
                        if(!clip.Dialogue && clip.Precise && HasWhisper && clip.Data.Length <= 16000*2*5 && !CommandRouter.Wake(text,out wakeRest)) {
                            try {
                                string improved=Whisper(clip.Data,cancel.Token);
                                if(CommandRouter.Wake(improved,out wakeRest)) { text=improved; engine="Whisper"; }
                            } catch(OperationCanceledException) { throw; } catch {}
                        }
                        if(!cancel.IsCancellationRequested) Recognized?.Invoke(text.Trim(),engine,clip.Dialogue);
                    } catch(OperationCanceledException) { break; }
                    catch(Exception ex) { if(!cancel.IsCancellationRequested) Error?.Invoke("Распознавание: "+ex.Message); }
                }
            } catch(OperationCanceledException) {} finally { model.Dispose(); }
        }
        private static string JsonText(string json)
        {
            var values=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(json);
            return values!=null && values.ContainsKey("text") ? Convert.ToString(values["text"]) : "";
        }
        private static string Q(string value) { return "\""+value+"\""; }
        private static string Whisper(byte[] pcm,CancellationToken token)
        {
            string sub="NOVA-"+Guid.NewGuid().ToString("N"), dir=Path.Combine(BaseDir,"whisper",sub); Directory.CreateDirectory(dir);
            string wav=Path.Combine(dir,"speech.wav"), output=Path.Combine(dir,"result");
            string exe=Path.Combine(BaseDir,"whisper","whisper-cli.exe");
            try {
                using(var writer=new WaveFileWriter(wav,new WaveFormat(16000,16,1))) writer.Write(pcm,0,pcm.Length);
                int threads=Math.Max(1,Math.Min(4,Environment.ProcessorCount/2));
                var args="-m ggml-base.bin -f "+Q(Path.Combine(sub,"speech.wav"))+" -l ru -t "+threads+" -ng -nt -otxt -of "+Q(Path.Combine(sub,"result"));
                using(var process=Process.Start(new ProcessStartInfo(exe,args) { WorkingDirectory=Path.GetDirectoryName(exe), UseShellExecute=false, CreateNoWindow=true })) {
                    var watch=Stopwatch.StartNew();
                    try { while(!process.WaitForExit(100)) { token.ThrowIfCancellationRequested(); if(watch.Elapsed.TotalSeconds>35) throw new TimeoutException("Whisper не успел"); } }
                    finally { if(!process.HasExited) { try { process.Kill(); process.WaitForExit(2000); } catch {} } }
                    if(process.ExitCode!=0 || !File.Exists(output+".txt")) throw new InvalidOperationException("Whisper недоступен (код "+process.ExitCode+")");
                }
                return File.ReadAllText(output+".txt").Trim();
            } finally { try { Directory.Delete(dir,true); } catch {} }
        }
        public void Dispose()
        {
            lock(gate) { if(disposed) return; disposed=true; ClearClip(); cancel.Cancel(); queue.CompleteAdding(); }
            try { mic.StopRecording(); } catch {} mic.Dispose();
            worker.ContinueWith(t=>{queue.Dispose();cancel.Dispose();},TaskScheduler.Default);
        }
    }
}
