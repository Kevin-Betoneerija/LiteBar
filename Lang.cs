using System.Globalization;
using System.Text.RegularExpressions;

namespace LiteBar
{
    /// <summary>Äpi keel (inglise, eesti või vene). Tekstid on kirjas kolmikuna kohe seal, kus neid kasutatakse.</summary>
    internal static class Lang
    {
        public static string Code = "en";
        public static CultureInfo Culture = CultureInfo.GetCultureInfo("en-US");
        static int index;

        public static void Set(string language)
        {
            index = language == "et" ? 1 : language == "ru" ? 2 : 0;
            Code = new string[] { "en", "et", "ru" }[index];
            Culture = CultureInfo.GetCultureInfo(new string[] { "en-US", "et-EE", "ru-RU" }[index]);
        }

        public static string T(string en, string et, string ru) { return index == 2 ? ru : index == 1 ? et : en; }

        /// <summary>"English|Eesti|Русский" (seadete atribuutidest).</summary>
        public static string Pair(string all)
        {
            string[] parts = all.Split('|');
            return index < parts.Length ? parts[index] : parts[0];
        }

        static readonly Regex Token = new Regex(@"\[\[([^\[\]|]*)\|([^\[\]|]*)\|([^\[\]]*)\]\]");

        /// <summary>XAML-failides on tekstid kujul [[English|Eesti|Русский]].</summary>
        public static string Xaml(string xaml)
        {
            return Token.Replace(xaml, delegate(Match m) { return m.Groups[index + 1].Value; });
        }
    }
}
