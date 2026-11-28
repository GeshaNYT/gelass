using System.Globalization;

namespace GlassFolders
{
    /// язык интерфейса: по умолчанию как у Windows (русский или британский английский),
    /// но его можно переключить в окне Gelass (RU / EN)
    static class L
    {
        static bool ru = Detect();
        public static bool Ru { get { return ru; } }

        public static bool SystemIsRussian { get { return Detect(); } }
        static bool Detect()
        {
            try { return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ru"; }
            catch { return false; }
        }
        /// "ru", "en" или пусто (= как у Windows)
        public static void Set(string lang)
        {
            if (lang == "ru") ru = true;
            else if (lang == "en") ru = false;
            else ru = Detect();
        }
        public static string S(string ru_, string en) { return ru ? ru_ : en; }
    }
}
