using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Speech.Synthesis;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using NAudio.Wave;
using NAudio.CoreAudioApi;

namespace NOVA_AI_Desktop
{
    public partial class MainWindow : Window
    {
        private AudioCapture audio;
        private SpeechSynthesizer speaker;
        private Prompt speakingPrompt;
        private bool dialogue, processing, closing;
        private int generation;
        private IntPtr lastWindow;
        private string note = "";
        private const string HelpText = "Открывай приложения: браузер, YouTube, Google, Блокнот, Калькулятор, Проводник, Загрузки, Документы, Изображения, Paint, Steam, Дота, настройки экрана и звука.\nУправление: сделай потише, прибавь громкость, выключи звук, включи звук, приостанови видео, следующий трек.\nОкна: сверни окно, разверни окно, закрой окно (с подтверждением), покажи рабочий стол, что у меня запущено?\nИнструменты: который час, какое сегодня число, сделай скриншот (с подтверждением), напиши заметку, найди в интернете ...\nРежим: перестань слушать, выключи микрофон.";
        [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint processId);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd,int command);
        [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd,uint msg,IntPtr wParam,IntPtr lParam);
        private readonly DispatcherTimer tracker;

        public MainWindow()
        {
            InitializeComponent();
            for(int i=0;i<WaveIn.DeviceCount;i++) Microphones.Items.Add(WaveIn.GetCapabilities(i).ProductName);
            if(Microphones.Items.Count>0) Microphones.SelectedIndex=0;
            try {
                speaker=new SpeechSynthesizer();
                var ru=speaker.GetInstalledVoices().FirstOrDefault(v=>v.Enabled && v.VoiceInfo.Culture.TwoLetterISOLanguageName=="ru");
                if(ru==null) { speaker.Dispose(); speaker=null; }
                else { speaker.SelectVoice(ru.VoiceInfo.Name); speaker.Rate=1; speaker.Volume=85; speaker.SpeakCompleted+=SpeakerCompleted; }
            } catch { try { speaker?.Dispose(); } catch {} speaker=null; }
            if(speaker==null) { Voice.IsChecked=false; Voice.IsEnabled=false; Voice.ToolTip="Русский голос Windows TTS не установлен"; }
            if(!AudioCapture.HasWhisper) { Precise.IsChecked=false; Precise.IsEnabled=false; }
            EngineInfo.Text=AudioCapture.HasWhisper ? "Vosk: активация · Whisper Base: команды" : "Vosk: активен. Whisper не найден в папке сборки.";
            tracker=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(350) };
            tracker.Tick+=(s,e)=>{ var hwnd=GetForegroundWindow(); if(IsOrdinaryWindow(hwnd)) lastWindow=hwnd; };
            tracker.Start();
            LoadSettings();
            AddLog("NOVA","Готова. Включи микрофон, затем скажи «Привет, Нова» или нажми «Начать диалог». Повторять имя после каждой команды не нужно.");
            if(speaker==null) AddLog("Система","Русский голос Windows не найден. Ответы отображаются текстом.");
        }
        private void AddLog(string who,string line)
        {
            LogText.AppendText(DateTime.Now.ToString("HH:mm")+"  "+who+"  "+line+Environment.NewLine+Environment.NewLine);
            if(LogText.Text.Length>25000) LogText.Text=LogText.Text.Substring(LogText.Text.Length-16000);
            LogText.ScrollToEnd();
        }
        private void RefreshStatus()
        {
            if(audio==null) { StatusText.Text="Микрофон выключен"; DetailText.Text="Нажми «Включить» для голосового управления."; }
            else if(speakingPrompt!=null) { StatusText.Text="Отвечаю…"; DetailText.Text="Во время ответа микрофон временно не анализируется."; }
            else if(processing) { StatusText.Text="Распознаю речь…"; DetailText.Text="Подожди, пока появится следующая фраза."; }
            else if(dialogue) { StatusText.Text="Диалог активен"; DetailText.Text="Говори обычные команды без повторения «Нова»."; }
            else { StatusText.Text="Ожидаю активации"; DetailText.Text="Скажи «Привет, Нова» или начни диалог кнопкой."; }
            DialogButton.Content=dialogue?"Завершить диалог":"Начать диалог";
            DialogButton.IsEnabled=audio!=null&&!processing&&speakingPrompt==null;
            Orb.Fill=new SolidColorBrush((Color)ColorConverter.ConvertFromString(audio==null?"#1B4155":dialogue?"#167A83":"#265B75"));
            if(audio==null||processing||speakingPrompt!=null) MicLevel.Value=0;
        }
        private void Post(Action callback) { if(!closing) Dispatcher.BeginInvoke(callback); }
        private void StartButton_Click(object sender,RoutedEventArgs e)
        {
            if(audio!=null) return;
            if(Microphones.SelectedIndex<0) { AddLog("Ошибка","Подключи микрофон."); return; }
            try {
                var session=new AudioCapture(Microphones.SelectedIndex);
                audio=session; int id=++generation;
                session.Level+=value=>Post(()=>{ if(id==generation && audio!=null && !processing && speakingPrompt==null) MicLevel.Value=value; });
                session.Processing+=()=>Post(()=>{ if(id==generation&&audio!=null) { processing=true; RefreshStatus(); } });
                session.Recognized+=(text,engine,wasDialogue)=>Post(()=>{ if(id==generation&&audio!=null) OnRecognized(text,engine,wasDialogue); });
                session.Error+=error=>Post(()=>{ if(id==generation&&audio!=null) { StopListening(); AddLog("Ошибка",error); } });
                ApplySettings(); dialogue=false; session.Dialogue=false; session.Start();
                StartButton.IsEnabled=false; StopButton.IsEnabled=true; Microphones.IsEnabled=false;
                RefreshStatus();
            } catch(Exception ex){ StopListening(); AddLog("Ошибка",ex.Message+" Проверь микрофон и папку model."); }
        }
        private void StopButton_Click(object sender,RoutedEventArgs e) { StopListening(); AddLog("NOVA","Микрофон выключен."); }
        private void StopListening()
        {
            generation++; var previous=audio; audio=null; dialogue=false; processing=false;
            try { previous?.Dispose(); } catch {}
            speakingPrompt=null; try { speaker?.SpeakAsyncCancelAll(); } catch {}
            StartButton.IsEnabled=true; StopButton.IsEnabled=false; Microphones.IsEnabled=true;
            RefreshStatus();
        }
        private void SettingsChanged(object sender,RoutedEventArgs e) { ApplySettings(); }
        private void ApplySettings()
        {
            if(audio==null || Gain==null || Sensitivity==null || Precise==null) return;
            audio.GainPercent=(int)Gain.Value; audio.Sensitivity=(int)Sensitivity.Value;
            audio.Precise=Precise.IsChecked==true;
        }
        private void SetDialogue(bool value)
        {
            audio?.Pause();
            dialogue=value;
            if(audio!=null) audio.Dialogue=value;
            RefreshStatus();
        }
        private void DialogButton_Click(object sender,RoutedEventArgs e)
        {
            if(audio==null||processing) return;
            SetDialogue(!dialogue); Respond(dialogue?"Слушаю.":"Диалог завершён.");
        }
        private void OnRecognized(string text,string engine,bool wasDialogue)
        {
            processing=false;
            if(string.IsNullOrWhiteSpace(text)||wasDialogue!=dialogue) { Resume(); return; }
            if(!dialogue) {
                string command;
                if(!CommandRouter.Wake(text,out command)) { Resume(); return; }
                SetDialogue(true);
                HeardText.Text=text; AddLog("Ты · "+engine,text);
                if(string.IsNullOrWhiteSpace(command)) { Respond("Слушаю."); return; }
                Execute(command); return;
            }
            HeardText.Text=text; AddLog("Ты · "+engine,text); ManualText.Text=text;
            string rest;
            if(CommandRouter.Wake(text,out rest)&&rest.Length==0) { Respond("Слушаю."); return; }
            Execute(text);
        }
        private void Resume() { processing=false; audio?.Resume(); RefreshStatus(); }
        private void Respond(string text,bool say=true)
        {
            AddLog("NOVA",text);
            if(say&&audio!=null&&speaker!=null&&Voice.IsChecked==true) {
                try {
                    audio.Pause(); speakingPrompt=null; speaker.SpeakAsyncCancelAll();
                    speakingPrompt=speaker.SpeakAsync(text); RefreshStatus(); return;
                } catch { speakingPrompt=null; }
            }
            Resume();
        }
        private void SpeakerCompleted(object sender,SpeakCompletedEventArgs e)
        {
            Post(()=>{ if(speakingPrompt!=e.Prompt) return; speakingPrompt=null; Resume(); });
        }
        private void Clear_Click(object sender,RoutedEventArgs e) { LogText.Clear(); }
        private void Help_Click(object sender,RoutedEventArgs e) { AddLog("Команды",HelpText); }
        private void CopyNote_Click(object sender,RoutedEventArgs e)
        {
            if(string.IsNullOrEmpty(note)) { AddLog("NOVA","Сначала скажи «Напиши ...»."); return; }
            try { Clipboard.SetText(note); AddLog("NOVA","Заметка скопирована. Вставь её в нужное поле самостоятельно."); }
            catch(Exception ex) { AddLog("Ошибка",ex.Message); }
        }
        private void Send_Click(object sender,RoutedEventArgs e) { RunManual(); }
        private void Manual_KeyDown(object sender,KeyEventArgs e) { if(e.Key==System.Windows.Input.Key.Enter) { e.Handled=true; RunManual(); } }
        private void RunManual()
        {
            if(processing||speakingPrompt!=null) { AddLog("NOVA","Дождись окончания распознавания."); return; }
            string text=ManualText.Text.Trim(); if(text.Length==0) return;
            ManualText.Clear(); audio?.Pause(); HeardText.Text=text; AddLog("Ты · текст",text); Execute(text);
        }
        private void Execute(string raw)
        {
            try {
                var intent=CommandRouter.Parse(raw);
                switch(intent.Name) {
                    case "sleep": SetDialogue(false); Respond("Диалог завершён."); break;
                    case "stop": StopListening(); AddLog("NOVA","Микрофон выключен."); break;
                    case "cancel": Respond("Команда отменена.",false); break;
                    case "hello": Respond("Я слышу тебя."); break;
                    case "thanks": Respond("Пожалуйста."); break;
                    case "time": Respond("Сейчас "+DateTime.Now.ToString("HH:mm")); break;
                    case "date": Respond(DateTime.Now.ToString("dddd, d MMMM yyyy",new CultureInfo("ru-RU"))); break;
                    case "help": Respond(HelpText,false); break;
                    case "open": Respond(OpenKnown(intent.Value)); break;
                    case "volume_up": ChangeVolume(int.Parse(intent.Value)/100f,null); Respond("Громче."); break;
                    case "volume_down": ChangeVolume(-int.Parse(intent.Value)/100f,null); Respond("Тише."); break;
                    case "volume_set": ChangeVolume(0,null,int.Parse(intent.Value)/100f); Respond("Громкость установлена на "+intent.Value+" процентов.",false); break;
                    case "mute": ChangeVolume(0,true); Respond("Звук выключен.",false); break;
                    case "unmute": ChangeVolume(0,false); Respond("Звук включён."); break;
                    case "media_play": PressKey(0xB3); Respond("Переключаю воспроизведение.",false); break;
                    case "media_next": PressKey(0xB0); Respond("Следующий трек.",false); break;
                    case "media_previous": PressKey(0xB1); Respond("Предыдущий трек.",false); break;
                    case "desktop": Chord(0x5B,0x44); Respond("Переключаю рабочий стол.",false); break;
                    case "minimize": case "maximize": case "close": WindowAction(intent.Name); break;
                    case "running": Respond(RunningApps(),false); break;
                    case "screenshot":
                        if(Confirm("Открыть инструмент снимка экрана? Ты сам выберешь область.")) { OpenUri("ms-screenclip:"); Respond("Выбери область для снимка.",false); }
                        else Respond("Отменено.",false); break;
                    case "search":
                        if(Confirm("Открыть браузер с запросом:\n"+intent.Value+"?")) { OpenUri("https://www.google.com/search?q="+Uri.EscapeDataString(intent.Value)); Respond("Открываю поиск.",false); }
                        else Respond("Отменено.",false); break;
                    case "note":
                        note=intent.Value; Respond("Заметка готова: "+note+"\nНажми «Копировать заметку», если нужно её вставить.",false); break;
                    default: Respond("Не распознана поддерживаемая команда. Можешь исправить фразу в поле ввода или открыть список команд.",false); break;
                }
            } catch(Exception ex) { Respond("Не получилось: "+ex.Message,false); }
        }
        private bool Confirm(string message)
        {
            audio?.Pause(); return MessageBox.Show(this,message,"Подтверждение NOVA",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
        }
        private static void OpenUri(string uri) { Process.Start(new ProcessStartInfo(uri){UseShellExecute=true}); }
        private static void OpenWindows(string filename) { Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,filename)){UseShellExecute=true}); }
        private static void OpenFolder(string path) { if(!Directory.Exists(path)) throw new DirectoryNotFoundException("Папка не найдена."); Process.Start(new ProcessStartInfo(path){UseShellExecute=true}); }
        private static string OpenKnown(string key)
        {
            switch(key) {
                case "browser": OpenUri("https://www.google.com/"); return "Открываю браузер.";
                case "google": OpenUri("https://www.google.com/"); return "Открываю Google.";
                case "youtube": OpenUri("https://www.youtube.com/"); return "Открываю YouTube.";
                case "notepad": OpenWindows("notepad.exe"); return "Открываю Блокнот.";
                case "calculator": OpenWindows("calc.exe"); return "Открываю Калькулятор.";
                case "explorer": Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe")){UseShellExecute=true}); return "Открываю Проводник.";
                case "downloads": OpenFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads")); return "Открываю Загрузки.";
                case "documents": OpenFolder(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)); return "Открываю Документы.";
                case "pictures": OpenFolder(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)); return "Открываю Изображения.";
                case "music": OpenFolder(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)); return "Открываю Музыку.";
                case "desktopfolder": OpenFolder(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)); return "Открываю файлы рабочего стола.";
                case "paint": OpenWindows("mspaint.exe"); return "Открываю Paint.";
                case "calendar": OpenUri("outlookcal:"); return "Открываю календарь.";
                case "clock": OpenUri("ms-clock:"); return "Открываю Часы.";
                case "wikipedia": OpenUri("https://ru.wikipedia.org/"); return "Открываю Википедию.";
                case "maps": OpenUri("https://maps.google.com/"); return "Открываю карты.";
                case "steam": OpenUri("steam://open/library"); return "Открываю Steam.";
                case "dota": OpenUri("steam://rungameid/570"); return "Запускаю Dota 2 через Steam.";
                case "settings": OpenUri("ms-settings:"); return "Открываю настройки.";
                case "display": OpenUri("ms-settings:display"); return "Открываю параметры экрана.";
                case "sound": OpenUri("ms-settings:sound"); return "Открываю параметры звука.";
                case "wifi": OpenUri("ms-settings:network-wifi"); return "Открываю параметры сети.";
                default: throw new InvalidOperationException("Неизвестное приложение.");
            }
        }
        private static void ChangeVolume(float delta,bool? mute,float? absolute=null)
        {
            using(var devices=new MMDeviceEnumerator())
            using(var endpoint=devices.GetDefaultAudioEndpoint(DataFlow.Render,Role.Multimedia)) {
                if(mute.HasValue) endpoint.AudioEndpointVolume.Mute=mute.Value;
                else endpoint.AudioEndpointVolume.MasterVolumeLevelScalar=Math.Max(0,Math.Min(1,absolute ?? (endpoint.AudioEndpointVolume.MasterVolumeLevelScalar+delta)));
            }
        }
        private static void PressKey(byte key) { keybd_event(key,0,0,UIntPtr.Zero); keybd_event(key,0,2,UIntPtr.Zero); }
        private static void Chord(byte first,byte second) { keybd_event(first,0,0,UIntPtr.Zero); PressKey(second); keybd_event(first,0,2,UIntPtr.Zero); }
        private static readonly HashSet<string> OrdinaryApps=new HashSet<string>(StringComparer.OrdinalIgnoreCase) {"notepad","CalculatorApp","Calculator","mspaint","PaintApp","explorer","chrome","msedge","firefox","opera","brave","steam","dota2","WINWORD","EXCEL","POWERPNT","vlc","Spotify","Photos","Microsoft.Photos"};
        private static bool IsOrdinaryWindow(IntPtr hwnd)
        {
            if(hwnd==IntPtr.Zero||!IsWindow(hwnd)) return false;
            try { uint id; GetWindowThreadProcessId(hwnd,out id); using(var p=Process.GetProcessById((int)id)) return OrdinaryApps.Contains(p.ProcessName); }
            catch { return false; }
        }
        private void WindowAction(string action)
        {
            var hwnd=GetForegroundWindow();
            if(!IsOrdinaryWindow(hwnd)) hwnd=lastWindow;
            if(!IsOrdinaryWindow(hwnd)) { Respond("Не найдено поддерживаемое окно. Сначала активируй нужную программу.",false); return; }
            if(action=="close") {
                uint id; GetWindowThreadProcessId(hwnd,out id); string name;
                using(var p=Process.GetProcessById((int)id)) name=p.MainWindowTitle;
                if(!Confirm("Закрыть окно «"+name+"»? Несохранённые изменения могут потребовать сохранения.")) { Respond("Отменено.",false); return; }
                uint currentId; GetWindowThreadProcessId(hwnd,out currentId);
                if(currentId!=id||!IsOrdinaryWindow(hwnd)||!PostMessage(hwnd,0x0010,IntPtr.Zero,IntPtr.Zero)) { Respond("Окно больше недоступно.",false); return; }
                Respond("Запрошено закрытие окна.",false); return;
            }
            ShowWindow(hwnd,action=="minimize"?6:3); Respond(action=="minimize"?"Сворачиваю окно.":"Разворачиваю окно.",false);
        }
        private static string RunningApps()
        {
            var names=new List<string>();
            foreach(var p in Process.GetProcesses()) using(p) { try { if(p.MainWindowHandle!=IntPtr.Zero&&!string.IsNullOrWhiteSpace(p.MainWindowTitle)&&OrdinaryApps.Contains(p.ProcessName)) names.Add(p.ProcessName); } catch {} }
            return names.Count==0?"Поддерживаемые открытые программы не найдены.":"Открытые программы: "+string.Join(", ",names.Distinct().OrderBy(x=>x));
        }
        private static string SettingsPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NOVA AI","settings.txt"); } }
        private void LoadSettings()
        {
            try {
                var lines=File.ReadAllLines(SettingsPath);
                int g,s,d;
                if(lines.Length>=5) {
                    if(int.TryParse(lines[0],out g)) Gain.Value=Math.Max(100,Math.Min(800,g));
                    if(int.TryParse(lines[1],out s)) Sensitivity.Value=Math.Max(0,Math.Min(100,s));
                    if(int.TryParse(lines[2],out d)&&d>=0&&d<Microphones.Items.Count) Microphones.SelectedIndex=d;
                    if(Precise.IsEnabled) Precise.IsChecked=lines[3]=="1";
                    if(Voice.IsEnabled) Voice.IsChecked=lines[4]=="1";
                }
            } catch {}
        }
        private void SaveSettings()
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)); File.WriteAllLines(SettingsPath,new[]{((int)Gain.Value).ToString(),((int)Sensitivity.Value).ToString(),Microphones.SelectedIndex.ToString(),Precise.IsChecked==true?"1":"0",Voice.IsChecked==true?"1":"0"}); } catch {}
        }
        protected override void OnClosed(EventArgs e)
        {
            SaveSettings(); closing=true; tracker.Stop(); StopListening(); speaker?.Dispose(); base.OnClosed(e);
        }
    }
}
