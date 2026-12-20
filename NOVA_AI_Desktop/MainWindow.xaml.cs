using System;
using System.Diagnostics;
using System.Globalization;
using System.Speech.Recognition;
using System.Speech.Synthesis;
using System.Runtime.InteropServices;
using System.Windows;

namespace NOVA_AI_Desktop
{
    public partial class MainWindow : Window
    {
        private SpeechRecognitionEngine recognizer;
        private readonly SpeechSynthesizer speaker = new SpeechSynthesizer();
        private bool active;
        private bool waitingForCommand;
        private DateTime commandDeadline;

        [DllImport("user32.dll")] private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
        private const uint KEYUP = 0x0002;

        public MainWindow()
        {
            InitializeComponent();
            speaker.Rate = 0;
            speaker.Volume = 90;
            AddLog("NOVA AI готова. Нажми «Запустить» и скажи: «Привет, Нова».");
            speaker.SpeakCompleted += (s, e) => { if (active) Dispatcher.BeginInvoke(new Action(StartRecognition)); };
        }

        private void AddLog(string line)
        {
            Dispatcher.Invoke(() => { LogText.Text += line + Environment.NewLine; });
        }

        private void SetStatus(string value) => Dispatcher.Invoke(() => StatusText.Text = value);

        private void StartButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var culture = new CultureInfo("ru-RU");
                recognizer = new SpeechRecognitionEngine(culture);
                recognizer.LoadGrammar(new DictationGrammar());
                recognizer.SetInputToDefaultAudioDevice();
                recognizer.SpeechRecognized += Recognizer_SpeechRecognized;
                recognizer.RecognizeCompleted += (s, args) => { if (active && args.Error == null) StartRecognition(); };
                active = true;
                StartButton.IsEnabled = false;
                StopButton.IsEnabled = true;
                SetStatus("Слушаю: «Привет, Нова»");
                AddLog("Система: микрофон включён. Скажи «Привет, Нова».");
                StartRecognition();
            }
            catch (Exception ex)
            {
                active = false;
                SetStatus("Не удалось запустить распознавание речи");
                AddLog("Ошибка: " + ex.Message);
                MessageBox.Show("Проверь, что в Windows установлен русский пакет распознавания речи и доступен микрофон.\n\n" + ex.Message, "NOVA AI");
                StartButton.IsEnabled = true;
                StopButton.IsEnabled = false;
            }
        }

        private void StartRecognition()
        {
            if (!active || recognizer == null) return;
            try { recognizer.RecognizeAsyncCancel(); } catch { }
            try { recognizer.RecognizeAsync(RecognizeMode.Multiple); } catch { }
        }

        private void Recognizer_SpeechRecognized(object sender, SpeechRecognizedEventArgs e)
        {
            if (e.Result.Confidence < 0.55) return;
            string phrase = e.Result.Text.ToLowerInvariant().Trim();
            AddLog("Ты: " + phrase);
            if (waitingForCommand)
            {
                if (DateTime.Now > commandDeadline) waitingForCommand = false;
                else { waitingForCommand = false; ExecuteCommand(phrase); return; }
            }
            if (phrase.Contains("привет нова") || phrase == "нова" || phrase.StartsWith("нова "))
            {
                waitingForCommand = true;
                commandDeadline = DateTime.Now.AddSeconds(8);
                Speak("Слушаю. Какая команда?");
                SetStatus("Жду команду…");
            }
        }

        private void Speak(string text)
        {
            AddLog("NOVA: " + text);
            try { recognizer?.RecognizeAsyncCancel(); } catch { }
            try { speaker.SpeakAsyncCancelAll(); speaker.SpeakAsync(text); }
            catch { if (active) StartRecognition(); }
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
                else if (Has(c, "стоп", "остановись")) { Speak("Отключаю прослушивание."); StopButton_Click(this, null); }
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
            active = false; waitingForCommand = false;
            try { recognizer?.RecognizeAsyncCancel(); recognizer?.Dispose(); recognizer = null; } catch { }
            try { speaker.SpeakAsyncCancelAll(); } catch { }
            StartButton.IsEnabled = true; StopButton.IsEnabled = false;
            SetStatus("Остановлено — микрофон не используется");
            AddLog("Система: прослушивание остановлено.");
        }

        protected override void OnClosed(EventArgs e)
        { StopButton_Click(this, null); speaker.Dispose(); base.OnClosed(e); }
    }
}
