using System;
using System.Text.RegularExpressions;
using System.Collections.Generic;

namespace NOVA_AI_Desktop
{
    public sealed class Intent
    {
        public readonly string Name, Value;
        public Intent(string name, string value = "") { Name = name; Value = value; }
    }
    public static class CommandRouter
    {
        public static string Normalize(string text)
        {
            return Regex.Replace(Regex.Replace((text ?? "").ToLowerInvariant().Replace('ё','е'), @"[^\p{L}\p{N}\s-]", " "), @"\s+", " ").Trim();
        }
        public static bool Wake(string text, out string rest)
        {
            var n = Normalize(text);
            var m = Regex.Match(n, @"^(?:привет\s+|эй\s+|слушай\s+)?(?:нова|ново|новая|nova)(?:\s+|$)");
            rest = m.Success ? n.Substring(m.Length).Trim() : n;
            return m.Success;
        }
        private static bool Is(string s, string pattern) { return Regex.IsMatch(s, "^(?:" + pattern + ")$"); }
        public static Intent Parse(string raw)
        {
            var c = Normalize(raw);
            string rest; if (Wake(c,out rest)) c = rest;
            c = Regex.Replace(c, @"^(?:(?:пожалуйста|можешь|можно|давай|будь добр|а еще|так|ну)\s+)+", "");
            c = Regex.Replace(c, @"\s+(?:пожалуйста|мне|сейчас|на компьютере|на ноутбуке)$", "");
            if (c.Length == 0) return new Intent("unknown");
            // Explicit opt-out and negation are checked before any executable intent.
            if (Is(c,@"(?:перестань|прекрати|не надо|не нужно) (?:меня )?слушать|пауза|спящий режим|засни|хватит слушать|жди нову|отключи диалог|выйди из диалога")) return new Intent("sleep");
            if (Is(c,@"(?:выключи|отключи) микрофон|останови прослушивание|стоп микрофон")) return new Intent("stop");
            if (Regex.IsMatch(c,@"\b(?:не|нет|нельзя|отмена)\b")) return new Intent("cancel");
            var volume = Regex.Match(c,@"^(?:установи|поставь|сделай) (?:громкость|звук) (?:на |до )?(\d{1,3})(?: процентов| процента| процент)?$");
            if(volume.Success) { int amount; if(int.TryParse(volume.Groups[1].Value,out amount)&&amount<=100) return new Intent("volume_set",amount.ToString()); return new Intent("unknown"); }
            volume = Regex.Match(c,@"^(прибавь|увеличь|подними|убавь|уменьши|снизь) (?:звук|громкость) на (\d{1,3}|десять|пять|двадцать)(?: процентов| процента| процент)?$");
            if(volume.Success) {
                string quantity=volume.Groups[2].Value; int amount;
                if(!int.TryParse(quantity,out amount)) amount=quantity=="пять"?5:quantity=="двадцать"?20:10;
                if(amount>100) return new Intent("unknown");
                return new Intent(Is(volume.Groups[1].Value,@"прибавь|увеличь|подними")?"volume_up":"volume_down",amount.ToString());
            }
            if (Is(c,@"(?:сделай |давай )?(?:чуть |немного )?(?:по)?громче|(?:прибавь|увеличь|подними) (?:звук|громкость)")) return new Intent("volume_up","10");
            if (Is(c,@"(?:сделай |давай )?(?:чуть |немного )?(?:по)?тише|(?:убавь|уменьши|снизь) (?:звук|громкость)")) return new Intent("volume_down","10");
            if (Is(c,@"(?:выключи|отключи|убери) звук|без звука|заглуши звук")) return new Intent("mute");
            if (Is(c,@"(?:включи|верни|восстанови) звук|со звуком")) return new Intent("unmute");
            if (Is(c,@"(?:поставь |включи )?пауз[ау] (?:музыки|видео)|приостанови (?:музыку|видео)|пауза воспроизведения|продолжи (?:музыку|видео|воспроизведение)|играй музыку")) return new Intent("media_play");
            if (Is(c,@"следующ(?:ий|ая|ее) (?:трек|песня|видео)|переключи трек")) return new Intent("media_next");
            if (Is(c,@"предыдущ(?:ий|ая|ее) (?:трек|песня|видео)")) return new Intent("media_previous");
            if (Is(c,@"который час|сколько времени|скажи время|время|какое время|сколько сейчас времени")) return new Intent("time");
            if (Is(c,@"какое сегодня число|какая сегодня дата|скажи дату|дата|какой сегодня день|какой день недели")) return new Intent("date");
            if (Is(c,@"что ты умеешь|помощь|команды|список команд|покажи команды")) return new Intent("help");
            if (Is(c,@"привет|здравствуй|как дела|ты здесь|ты меня слышишь|слышишь меня")) return new Intent("hello");
            if (Is(c,@"спасибо|благодарю|спасибо нова")) return new Intent("thanks");
            if (Is(c,@"(?:сделай|создай|сними) (?:скрин|скриншот|снимок экрана)|скриншот")) return new Intent("screenshot");
            if (Is(c,@"(?:сверни|уменьши) (?:это |активное |текущее )?окно")) return new Intent("minimize");
            if (Is(c,@"(?:разверни|максимизируй) (?:это |активное |текущее )?окно")) return new Intent("maximize");
            if (Is(c,@"закрой (?:это |активное |текущее )?окно")) return new Intent("close");
            if (Is(c,@"(?:покажи|открой) рабочий стол|сверни все окна")) return new Intent("desktop");
            if (Is(c,@"(?:что |какие программы )(?:у меня )?запущен[оы]|покажи (?:открытые|запущенные) программы|список программ")) return new Intent("running");
            // Free-form content is data only, never executed as code or a path.
            var m = Regex.Match(c,@"^(?:найди|поищи|поищи в интернете|найди в интернете|погугли) (.+)$");
            if (m.Success) return new Intent("search",Regex.Replace(m.Groups[1].Value,@"^в интернете\s+", ""));
            m = Regex.Match(raw ?? "",@"^(?:нова[, ]+)?(?:напиши|запиши|создай заметку|продиктуй)\s+(.+)$",RegexOptions.IgnoreCase);
            if (m.Success) return new Intent("note",m.Groups[1].Value.Trim());
            m = Regex.Match(c,@"^(?:открой|открывай|запусти|запускай|включи|включай|покажи|зайди в|перейди в|выведи) (.+)$");
            string target = m.Success ? m.Groups[1].Value : c;
            target = Regex.Replace(target,@"^(?:программу|приложение|сайт|папку|игру)\s+", "");
            foreach (var app in Apps) if (Is(target,app.Value)) return new Intent("open",app.Key);
            return new Intent("unknown");
        }
        private static readonly Dictionary<string,string> Apps = new Dictionary<string,string> {
            {"browser",@"браузер|интернет|гугл хром|хром|chrome|браузер по умолчанию"},
            {"google",@"гугл|google"}, {"youtube",@"ютуб|ютьюб|youtube|ю туб"},
            {"notepad",@"блокнот|нотпад|notepad"}, {"calculator",@"калькулятор|калькуляторчик|calc"},
            {"explorer",@"проводник|файлы|мой компьютер|этот компьютер"},
            {"downloads",@"загрузки|скачанные файлы|папка загрузок"}, {"documents",@"документы|мои документы"},
            {"pictures",@"изображения|картинки|мои фотографии|фотографии"}, {"music",@"музыка|моя музыка"},
            {"paint",@"пейнт|паинт|paint|рисовалку"}, {"calendar",@"календарь"},
            {"clock",@"часы|будильник|таймер"}, {"wikipedia",@"википедию|википедия|wikipedia"},
            {"maps",@"карты|гугл карты|google maps"}, {"steam",@"стим|steam"},
            {"dota",@"доту|дота|доту два|дота два|доту 2|дота 2|dota 2"},
            {"settings",@"настройки|параметры|настройки виндовс|параметры виндовс"},
            {"display",@"настройки экрана|параметры экрана|настройки дисплея"},
            {"sound",@"настройки звука|параметры звука"}, {"wifi",@"настройки вай фай|параметры вай фай|настройки сети"},
            {"desktopfolder",@"папку рабочего стола|файлы рабочего стола"}
        };
    }
}
