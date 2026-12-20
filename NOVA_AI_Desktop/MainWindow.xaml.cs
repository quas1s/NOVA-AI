using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Speech.Synthesis;
using System.Runtime.InteropServices;
using System.Windows;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using NAudio.Wave;
using Vosk;

namespace NOVA_AI_Desktop
{
    public partial class MainWindow : Window
    {
        private Model model;
        private VoskRecognizer recognizer;
        private WaveInEvent microphone;
        private SpeechSynthesizer speaker;
        private readonly object gate = new object();
        private volatile bool active, speaking;
        private bool waitingForCommand;
        private DateTime commandDeadline;
        private int generation;
        [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
        private const uint KEYUP = 2;
        public MainWindow()
        {
            InitializeComponent();
            try {
                speaker = new SpeechSynthesizer();
                var voice = speaker.GetInstalledVoices().FirstOrDefault(v => v.Enabled && v.VoiceInfo.Culture.Name == "ru-RU");
                if (voice != null) speaker.SelectVoice(voice.VoiceInfo.Name);
                else { speaker.Dispose(); speaker = null; AddLog("Русский голос TTS недоступен; ответы будут текстовыми."); }
                if (speaker != null) speaker.SpeakCompleted += (s,e) => { lock(gate) { recognizer?.Reset(); speaking = false; } };
            } catch { speaker = null; }
            AddLog("NOVA 2.0: локальное распознавание. Нажми Запустить.");
        }
        private void AddLog(string line) { LogText.Text += line + Environment.NewLine; if (LogText.Text.Length > 18000) LogText.Text = LogText.Text.Substring(8000); }
        private void SetStatus(string value) { StatusText.Text = value; }
        private void StartButton_Click(object sender, RoutedEventArgs e)
        {
            try {
                var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "model");
                if (!Directory.Exists(path)) throw new DirectoryNotFoundException("Папка model отсутствует. Распакуй весь архив сборки.");
                model = new Model(path);
                recognizer = new VoskRecognizer(model, 16000.0f);
                microphone = new WaveInEvent { WaveFormat = new WaveFormat(16000,16,1), BufferMilliseconds = 100 };
                int session = ++generation;
                microphone.DataAvailable += (s,args) => {
                    try {
                        string phrase = null;
                        lock(gate) {
                            if (!active || speaking || recognizer == null || session != generation) return;
                            if (recognizer.AcceptWaveform(args.Buffer,args.BytesRecorded)) {
                                var result = new JavaScriptSerializer().Deserialize<System.Collections.Generic.Dictionary<string,object>>(recognizer.Result());
                                if (result.ContainsKey("text")) phrase = Convert.ToString(result["text"]);
                            }
                        }
                        if (!string.IsNullOrWhiteSpace(phrase)) Dispatcher.BeginInvoke(new Action(() => { if(active && session == generation && !speaking) HandlePhrase(phrase); }));
                    } catch(Exception ex) { Dispatcher.BeginInvoke(new Action(() => { if(active && session == generation) { StopButton_Click(this,null); AddLog(ex.Message); } })); }
                };
                active = true; microphone.StartRecording();
                StartButton.IsEnabled = false; StopButton.IsEnabled = true;
                SetStatus("ОФЛАЙН • Слушаю: «Привет, Нова»");
            } catch(Exception ex) { StopButton_Click(this,null); AddLog("Ошибка: " + ex.Message); }
        }
        private void HandlePhrase(string phrase)
        {
            phrase = Regex.Replace(phrase.ToLowerInvariant().Trim(), @"\s+", " ");
            AddLog("Ты: " + phrase);
            var match = Regex.Match(phrase, @"^(?:привет )?нова(?: |$)");
            if (match.Success) {
                string rest = phrase.Substring(match.Length).Trim();
                if(rest.Length > 0) { waitingForCommand = false; ExecuteCommand(rest); return; }
                waitingForCommand = true; commandDeadline = DateTime.Now.AddSeconds(15);
                SetStatus("Жду команду…"); Speak("Слушаю."); return;
            }
            if(waitingForCommand && DateTime.Now <= commandDeadline) { waitingForCommand = false; ExecuteCommand(phrase); }
            else { waitingForCommand = false; SetStatus("ОФЛАЙН • Слушаю: «Привет, Нова»"); }
        }
        private void Speak(string text)
        {
            AddLog("NOVA: " + text);
            if (!waitingForCommand && active) SetStatus("ОФЛАЙН • Слушаю: «Привет, Нова»");
            if(speaker == null) return;
            try { lock(gate) { speaking = true; recognizer?.Reset(); } speaker.SpeakAsync(text); }
            catch { speaking = false; }
        }
        private void ExecuteCommand(string c)
        {
            SetStatus("Выполняю команду…");
            try
            {
                if (Has(c, "ютуб", "youtube")) { Process.Start(new ProcessStartInfo("https://www.youtube.com") { UseShellExecute = true }); Speak("Открываю YouTube."); }
                else if (Has(c, "гугл", "google", "браузер")) { Process.Start(new ProcessStartInfo("https://www.google.com") { UseShellExecute = true }); Speak("Открываю Google."); }
                else if (Has(c, "блокнот", "notepad")) { Process.Start("notepad.exe"); Speak("Открываю блокнот."); }
                else if (Has(c, "калькулятор", "калькулятор")) { Process.Start("calc.exe"); Speak("Открываю калькулятор."); }
                else if (Has(c, "проводник", "файлы")) { Process.Start("explorer.exe"); Speak("Открываю проводник."); }
                else if (Has(c, "громче")) { Key(0xAF); Speak("Делаю громче."); }
                else if (Has(c, "тише")) { Key(0xAE); Speak("Делаю тише."); }
                else if (Has(c, "выключи звук", "без звука")) { Key(0xAD); Speak("Переключаю звук."); }
                else if (Has(c, "время", "который час")) { Speak("Сейчас " + DateTime.Now.ToString("HH:mm")); }
                else if (Has(c, "помощь", "что ты умеешь")) { Speak("Я умею открывать YouTube, Google, блокнот, калькулятор и проводник, менять громкость и сообщать время."); }
                else if (Has(c, "стоп", "остановись")) { StopButton_Click(this, null); Speak("Отключаю прослушивание."); }
                else if (Has(c, "привет", "как дела")) Speak("Привет! Я готова выполнять команды.");
                else Speak("Пока я не знаю такую команду. Скажи помощь.");
            }
            catch (Exception ex) { AddLog("Ошибка выполнения: " + ex.Message); Speak("Не получилось выполнить команду."); }
        }

        private static bool Has(string text, params string[] values)
        { foreach (var value in values) if (text.Contains(value)) return true; return false; }

        private static void Key(byte key)
        { keybd_event(key, 0, 0, UIntPtr.Zero); keybd_event(key, 0, KEYUP, UIntPtr.Zero); }

        private void StopButton_Click(object sender, RoutedEventArgs e)
        {
            active = false; generation++; waitingForCommand = false;
            if(microphone != null) { try { microphone.StopRecording(); } catch {} microphone.Dispose(); microphone = null; }
            lock(gate) { recognizer?.Dispose(); recognizer = null; model?.Dispose(); model = null; }
            StartButton.IsEnabled = true; StopButton.IsEnabled = false;
            SetStatus("Остановлено — микрофон выключен");
        }
        protected override void OnClosed(EventArgs e) { StopButton_Click(this,null); speaker?.Dispose(); base.OnClosed(e); }
    }
}
