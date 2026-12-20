using System;
using System.Collections.Generic;
using System.Text;
using TeamCherry.Localization;

namespace SilksongDreamGauntlet
{
    internal static class LocalizationText
    {
        public static bool IsPersian => Language.CurrentLanguage() == LanguageCode.FA;

        public static string ShrinePrompt(bool hasNeedolin, bool hasElegy, int totalEnemies, int bestWave, int clears, bool isVoidMode = false)
        {
            if (IsPersian)
            {
                string title = isVoidMode ? "محراب ووید بل‌هارت" : "محراب رویای بل‌هارت";
                if (!hasNeedolin)
                    return Shape($"{title} - نیازمند نیدولین");
                if (!hasElegy)
                    return Shape($"{title} - نیازمند مرثیه اعماق (اکت 3)");

                string record = bestWave > 0
                    ? $" | رکورد: {bestWave}/{totalEnemies}" + (clears > 0 ? $" | پیروزی: {clears}" : "")
                    : "";
                string modeName = isVoidMode ? $"آزمون ووید ({totalEnemies} دشمن نخ‌سیاه" : $"آزمون رویا ({totalEnemies} دشمن";
                return Shape($"{modeName}{record}) - پایین + نیدولین");
            }

            string enTitle = isVoidMode ? "Bellhart Void Shrine" : "Bellhart Dream Shrine";
            if (!hasNeedolin)
                return $"{enTitle} — Needolin required";
            if (!hasElegy)
                return $"{enTitle} — Elegy of the Deep required (Act 3)";

            string enRecord = bestWave > 0
                ? $" | Best: {bestWave}/{totalEnemies}" + (clears > 0 ? $" | Clears: {clears}" : "")
                : "";
            string enMode = isVoidMode ? $"Void Gauntlet ({totalEnemies} Black-Threaded Foes" : $"Dream Gauntlet ({totalEnemies} Foes";
            return $"{enMode}{enRecord}) — Hold Down + Needolin";
        }

        public static string FormatVictoryReward(int rosaries, bool isVoidMode = false)
        {
            if (IsPersian)
                return Shape(isVoidMode
                    ? $"آزمون ووید کامل شد! (+{rosaries} تسبیح)"
                    : $"آزمون رویا کامل شد! (+{rosaries} تسبیح)");
            return isVoidMode
                ? $"Void Gauntlet Conquered! (+{rosaries} Rosaries)"
                : $"Dream Gauntlet Conquered! (+{rosaries} Rosaries)";
        }

        public static string ArenaIntro(int totalEnemies, bool isVoidMode = false, int enemiesPerWave = 1)
        {
            string countSuffix = enemiesPerWave > 1 ? $" (x{enemiesPerWave})" : "";
            if (IsPersian)
            {
                string countFa = enemiesPerWave > 1 ? $" (از هر دشمن x{enemiesPerWave})" : "";
                return Shape(isVoidMode
                    ? $"آزمون ووید - شکست {totalEnemies} دشمن تسخیرشده با نخ سیاه{countFa}"
                    : $"آزمون رویا - شکست {totalEnemies} دشمن یکی پس از دیگری{countFa}");
            }
            return isVoidMode
                ? $"Void Gauntlet — Defeat all {totalEnemies} Black-Threaded Foes{countSuffix}"
                : $"Dream Gauntlet — Defeat all {totalEnemies} Foes One by One{countSuffix}";
        }

        public static string EnemyCountTitle()
        {
            if (IsPersian)
                return Shape("از هر دشمن چند عدد بیاید؟");
            return "How Many of Each Enemy?";
        }

        public static string EnemyCountHint()
        {
            if (IsPersian)
                return Shape("چپ / راست: تغییر تعداد | پرش یا حمله: تأیید و شروع");
            return "Left / Right: change   |   Jump or Attack: confirm & start";
        }

        public static string MilestoneCleared(int waveNumber)
        {
            if (IsPersian)
                return Shape($"موج {waveNumber} پاکسازی شد! (+2 ماسک و ابریشم)");
            return $"Wave {waveNumber} Cleared! (+2 Masks & Silk)";
        }

        public static string ArenaFinalWave(bool isVoidMode = false)
        {
            if (IsPersian)
                return Shape(isVoidMode
                    ? "موج پایانی - آخرین دشمن ووید!"
                    : "موج پایانی - آخرین دشمن رویا!");
            return isVoidMode
                ? "Final Foe — Last Void Enemy of the Gauntlet!"
                : "Final Foe — Last Enemy of the Gauntlet!";
        }

        public static string ArenaVictory(bool isVoidMode = false)
        {
            if (IsPersian)
                return Shape(isVoidMode
                    ? "همه دشمنان ووید شکست خوردند! بازگشت به بل‌هارت..."
                    : "همه دشمنان رویا شکست خوردند! بازگشت به بل‌هارت...");
            return isVoidMode
                ? "All Void Foes Vanquished! Awakening in Bellhart..."
                : "All Dream Foes Vanquished! Awakening in Bellhart...";
        }

        public static string ExitGatePrompt()
        {
            if (IsPersian)
                return Shape("برای خروج از رویا، پایین + نیدولین را نگه دارید");
            return "Hold Down + Needolin to awaken in Bellhart";
        }

        public static string FormatHudLine(int currentOneBased, int total, string enemyDisplayName, bool isVoidMode = false, int enemiesPerWave = 1)
        {
            string countTag = enemiesPerWave > 1 ? $" x{enemiesPerWave}" : "";
            if (IsPersian)
            {
                string tag = isVoidMode ? " [ووید]" : "";
                // If SilksongPersian already shaped DisplayName into presentation forms, keep it visual-order
                if (PersianShaper.HasPresentationForms(enemyDisplayName))
                {
                    string prefixVisual = PersianShaper.ShapeAndReorder($"موج {currentOneBased} / {total}{tag}{countTag}");
                    return $"{enemyDisplayName}  -  {prefixVisual}";
                }
                return Shape($"موج {currentOneBased} / {total}{tag}{countTag}  -  {enemyDisplayName}");
            }
            string enTag = isVoidMode ? " [VOID]" : "";
            return $"Wave {currentOneBased} / {total}{enTag}{countTag}  —  {enemyDisplayName}";
        }

        private static readonly HashSet<string> _warnedMissingJournal = new HashSet<string>(StringComparer.Ordinal);

        public static string GetLocalizedEnemyName(EnemyManifestEntry entry)
        {
            if (!string.IsNullOrEmpty(entry.JournalName))
            {
                try
                {
                    EnemyJournalRecord rec = EnemyJournalManager.GetRecord(entry.JournalName);
                    if (rec != null)
                    {
                        string localized = rec.DisplayName.ToString();
                        if (!string.IsNullOrEmpty(localized) && !localized.StartsWith("!!"))
                            return localized;
                    }
                }
                catch { }

                if (_warnedMissingJournal.Add(entry.JournalName))
                {
                    DreamGauntletPlugin.Log.LogWarning(
                        $"[Localization] No enemy journal record named '{entry.JournalName}'; HUD will show the raw name.");
                }
            }

            return entry.JournalName ?? "Dream Foe";
        }

        public static string Shape(string text)
        {
            return PersianShaper.ShapeAndReorder(text);
        }
    }

    internal static class PersianShaper
    {
        private readonly struct GlyphForms
        {
            public readonly char Isolated;
            public readonly char Final;
            public readonly char Initial;
            public readonly char Medial;
            public readonly bool ConnectsNext;

            public GlyphForms(char iso, char fin, char ini, char med, bool connectsNext)
            {
                Isolated = iso;
                Final = fin;
                Initial = ini;
                Medial = med;
                ConnectsNext = connectsNext;
            }
        }

        private static readonly Dictionary<char, GlyphForms> _map = new Dictionary<char, GlyphForms>
        {
            { '\u0622', new GlyphForms('\uFE81', '\uFE82', '\uFE81', '\uFE82', false) }, // آ
            { '\u0627', new GlyphForms('\uFE8D', '\uFE8E', '\uFE8D', '\uFE8E', false) }, // ا
            { '\u0623', new GlyphForms('\uFE83', '\uFE84', '\uFE83', '\uFE84', false) }, // أ
            { '\u0625', new GlyphForms('\uFE87', '\uFE88', '\uFE87', '\uFE88', false) }, // إ
            { '\u0624', new GlyphForms('\uFE85', '\uFE86', '\uFE85', '\uFE86', false) }, // ؤ
            { '\u0626', new GlyphForms('\uFE89', '\uFE8A', '\uFE8B', '\uFE8C', true) },  // ئ
            { '\u0628', new GlyphForms('\uFE8F', '\uFE90', '\uFE91', '\uFE92', true) },  // ب
            { '\u067E', new GlyphForms('\uFB56', '\uFB57', '\uFB58', '\uFB59', true) },  // پ
            { '\u062A', new GlyphForms('\uFE95', '\uFE96', '\uFE97', '\uFE98', true) },  // ت
            { '\u062B', new GlyphForms('\uFE99', '\uFE9A', '\uFE9B', '\uFE9C', true) },  // ث
            { '\u062C', new GlyphForms('\uFE9D', '\uFE9E', '\uFE9F', '\uFEA0', true) },  // ج
            { '\u0686', new GlyphForms('\uFB7A', '\uFB7B', '\uFB7C', '\uFB7D', true) },  // چ
            { '\u062D', new GlyphForms('\uFEA1', '\uFEA2', '\uFEA3', '\uFEA4', true) },  // ح
            { '\u062E', new GlyphForms('\uFEA5', '\uFEA6', '\uFEA7', '\uFEA8', true) },  // خ
            { '\u062F', new GlyphForms('\uFEA9', '\uFEAA', '\uFEA9', '\uFEAA', false) }, // د
            { '\u0630', new GlyphForms('\uFEAB', '\uFEAC', '\uFEAB', '\uFEAC', false) }, // ذ
            { '\u0631', new GlyphForms('\uFEAD', '\uFEAE', '\uFEAD', '\uFEAE', false) }, // ر
            { '\u0632', new GlyphForms('\uFEAF', '\uFEB0', '\uFEAF', '\uFEB0', false) }, // ز
            { '\u0698', new GlyphForms('\uFB8A', '\uFB8B', '\uFB8A', '\uFB8B', false) }, // ژ
            { '\u0633', new GlyphForms('\uFEB1', '\uFEB2', '\uFEB3', '\uFEB4', true) },  // س
            { '\u0634', new GlyphForms('\uFEB5', '\uFEB6', '\uFEB7', '\uFEB8', true) },  // ش
            { '\u0635', new GlyphForms('\uFEB9', '\uFEBA', '\uFEBB', '\uFEBC', true) },  // ص
            { '\u0636', new GlyphForms('\uFEBD', '\uFEBE', '\uFEBF', '\uFEC0', true) },  // ض
            { '\u0637', new GlyphForms('\uFEC1', '\uFEC2', '\uFEC3', '\uFEC4', true) },  // ط
            { '\u0638', new GlyphForms('\uFEC5', '\uFEC6', '\uFEC7', '\uFEC8', true) },  // ظ
            { '\u0639', new GlyphForms('\uFEC9', '\uFECA', '\uFECB', '\uFECC', true) },  // ع
            { '\u063A', new GlyphForms('\uFECD', '\uFECE', '\uFECF', '\uFED0', true) },  // غ
            { '\u0641', new GlyphForms('\uFED1', '\uFED2', '\uFED3', '\uFED4', true) },  // ف
            { '\u0642', new GlyphForms('\uFED5', '\uFED6', '\uFED7', '\uFED8', true) },  // ق
            { '\u06A9', new GlyphForms('\uFB8E', '\uFB8F', '\uFB90', '\uFB91', true) },  // ک
            { '\u0643', new GlyphForms('\uFED9', '\uFEDA', '\uFEDB', '\uFEDC', true) },  // ك
            { '\u06AF', new GlyphForms('\uFB92', '\uFB93', '\uFB94', '\uFB95', true) },  // گ
            { '\u0644', new GlyphForms('\uFEDD', '\uFEDE', '\uFEDF', '\uFEE0', true) },  // ل
            { '\u0645', new GlyphForms('\uFEE1', '\uFEE2', '\uFEE3', '\uFEE4', true) },  // م
            { '\u0646', new GlyphForms('\uFEE5', '\uFEE6', '\uFEE7', '\uFEE8', true) },  // ن
            { '\u0648', new GlyphForms('\uFEED', '\uFEEE', '\uFEED', '\uFEEE', false) }, // و
            { '\u0647', new GlyphForms('\uFEE9', '\uFEEA', '\uFEEB', '\uFEEC', true) },  // ه
            { '\u0629', new GlyphForms('\uFE93', '\uFE94', '\uFE93', '\uFE94', false) }, // ة
            { '\u06CC', new GlyphForms('\uFBFC', '\uFBFD', '\uFBFE', '\uFBFF', true) },  // ی
            { '\u064A', new GlyphForms('\uFEF1', '\uFEF2', '\uFEF3', '\uFEF4', true) },  // ي
            { '\u0649', new GlyphForms('\uFEEF', '\uFEF0', '\uFEEF', '\uFEF0', false) }, // ى
            { '\u0621', new GlyphForms('\uFE80', '\uFE80', '\uFE80', '\uFE80', false) }, // ء
        };

        public static bool HasPresentationForms(string s)
        {
            if (string.IsNullOrEmpty(s))
                return false;

            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if ((c >= '\uFB50' && c <= '\uFDFF') || (c >= '\uFE70' && c <= '\uFEFF'))
                    return true;
            }
            return false;
        }

        private static bool ContainsBasePersian(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (_map.ContainsKey(c))
                    return true;

                // Arabic-script letters outside the shaping map (still RTL); digits/punctuation are excluded
                if ((c >= '\u0621' && c <= '\u063A') ||
                    (c >= '\u0641' && c <= '\u064A') ||
                    (c >= '\u066E' && c <= '\u06D3'))
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsCombiningMark(char c)
        {
            return (c >= '\u064B' && c <= '\u065F') || // harakat, tanwin, shadda, sukun, superscript alef
                   (c >= '\u0610' && c <= '\u061A') ||
                   c == '\u0670' ||
                   (c >= '\u06D6' && c <= '\u06ED');
        }

        private static bool IsArabicDigit(char c)
        {
            return (c >= '\u0660' && c <= '\u0669') || // Arabic-Indic digits
                   (c >= '\u06F0' && c <= '\u06F9');   // Extended Arabic-Indic (Persian) digits
        }

        public static string ShapeAndReorder(string input)
        {
            if (string.IsNullOrEmpty(input) || HasPresentationForms(input) || !ContainsBasePersian(input))
                return input;

            string shaped = ShapeChars(input);
            return ReorderRtl(shaped);
        }

        private static int PrevBaseIndex(string s, int index)
        {
            int j = index - 1;
            while (j >= 0 && IsCombiningMark(s[j]))
                j--;
            return j;
        }

        private static int NextBaseIndex(string s, int index)
        {
            int j = index + 1;
            while (j < s.Length && IsCombiningMark(s[j]))
                j++;
            return j;
        }

        private static string ShapeChars(string input)
        {
            StringBuilder sb = new StringBuilder(input.Length);
            for (int i = 0; i < input.Length; i++)
            {
                char cur = input[i];
                if (cur == '\u200C')
                    continue; // ZWNJ breaks join cleanly without rendering box

                if (IsCombiningMark(cur))
                {
                    // Keep diacritics after their base letter; they never take part in joining
                    sb.Append(cur);
                    continue;
                }

                // Lam-Alef ligatures
                if (cur == '\u0644' && i + 1 < input.Length)
                {
                    char nextAlef = input[i + 1];
                    char ligIso = '\0';
                    char ligFin = '\0';
                    if (nextAlef == '\u0627') { ligIso = '\uFEFB'; ligFin = '\uFEFC'; }
                    else if (nextAlef == '\u0622') { ligIso = '\uFEF5'; ligFin = '\uFEF6'; }
                    else if (nextAlef == '\u0623') { ligIso = '\uFEF7'; ligFin = '\uFEF8'; }
                    else if (nextAlef == '\u0625') { ligIso = '\uFEF9'; ligFin = '\uFEFA'; }

                    if (ligIso != '\0')
                    {
                        int ligPrevIdx = PrevBaseIndex(input, i);
                        bool prevLinks = ligPrevIdx >= 0 && _map.TryGetValue(input[ligPrevIdx], out GlyphForms pf) && pf.ConnectsNext;
                        sb.Append(prevLinks ? ligFin : ligIso);
                        i++;
                        continue;
                    }
                }

                if (!_map.TryGetValue(cur, out GlyphForms forms))
                {
                    sb.Append(cur);
                    continue;
                }

                int prevIdx = PrevBaseIndex(input, i);
                bool prevConnects = prevIdx >= 0 && _map.TryGetValue(input[prevIdx], out GlyphForms prevForms) && prevForms.ConnectsNext;
                int nextIdx = NextBaseIndex(input, i);
                bool nextConnects = forms.ConnectsNext && nextIdx < input.Length && _map.ContainsKey(input[nextIdx]);

                if (prevConnects && nextConnects)
                    sb.Append(forms.Medial);
                else if (prevConnects)
                    sb.Append(forms.Final);
                else if (nextConnects)
                    sb.Append(forms.Initial);
                else
                    sb.Append(forms.Isolated);
            }
            return sb.ToString();
        }

        private static string ReorderRtl(string shaped)
        {
            List<string> runs = new List<string>();
            List<bool> runIsLtr = new List<bool>();
            StringBuilder curRun = new StringBuilder();
            bool curIsLtr = false;

            for (int i = 0; i < shaped.Length; i++)
            {
                char c = shaped[i];
                bool isLtr = IsLtrChar(c);
                bool isRtl = IsRtlChar(c);

                if (curRun.Length == 0)
                {
                    if (IsCombiningMark(c))
                    {
                        // Orphan combining mark: keep it in the current run, never start an LTR run
                        curIsLtr = false;
                        curRun.Append(c);
                        continue;
                    }

                    if (!isLtr && !isRtl)
                    {
                        // Leading neutral char (e.g. bracket): resolve run direction from the next strong char
                        bool nextIsLtr = false;
                        for (int j = i + 1; j < shaped.Length; j++)
                        {
                            if (IsLtrChar(shaped[j])) { nextIsLtr = true; break; }
                            if (IsRtlChar(shaped[j])) { nextIsLtr = false; break; }
                        }
                        curIsLtr = nextIsLtr;
                        curRun.Append(MirrorBracketIfRtl(c, !curIsLtr));
                        continue;
                    }

                    curIsLtr = isLtr;
                    curRun.Append(c);
                    continue;
                }

                if (IsCombiningMark(c))
                {
                    // Diacritics stay attached to their base letter inside the same run
                    curRun.Append(c);
                    continue;
                }

                if (isLtr && !curIsLtr)
                {
                    runs.Add(curRun.ToString());
                    runIsLtr.Add(false);
                    curRun.Clear();
                    curIsLtr = true;
                    curRun.Append(c);
                }
                else if (isRtl && curIsLtr)
                {
                    runs.Add(curRun.ToString());
                    runIsLtr.Add(true);
                    curRun.Clear();
                    curIsLtr = false;
                    curRun.Append(MirrorBracketIfRtl(c, true));
                }
                else if (!isLtr && !isRtl && curIsLtr)
                {
                    // Neutral char after LTR: check if another LTR follows soon
                    bool ltrContinues = i + 1 < shaped.Length && IsLtrChar(shaped[i + 1]);
                    if (ltrContinues)
                    {
                        curRun.Append(c);
                    }
                    else
                    {
                        runs.Add(curRun.ToString());
                        runIsLtr.Add(true);
                        curRun.Clear();
                        curIsLtr = false;
                        curRun.Append(MirrorBracketIfRtl(c, true));
                    }
                }
                else
                {
                    curRun.Append(MirrorBracketIfRtl(c, !curIsLtr));
                }
            }

            if (curRun.Length > 0)
            {
                runs.Add(curRun.ToString());
                runIsLtr.Add(curIsLtr);
            }

            StringBuilder result = new StringBuilder(shaped.Length);
            for (int i = runs.Count - 1; i >= 0; i--)
            {
                string r = runs[i];
                if (runIsLtr[i])
                    result.Append(r);
                else
                    AppendReversedRtlRun(result, r);
            }
            return result.ToString();
        }

        private static void AppendReversedRtlRun(StringBuilder result, string run)
        {
            // Reverse by clusters so combining marks stay attached to the letter that precedes them
            int end = run.Length;
            while (end > 0)
            {
                int baseIdx = end - 1;
                while (baseIdx > 0 && IsCombiningMark(run[baseIdx]))
                    baseIdx--;

                for (int k = baseIdx; k < end; k++)
                    result.Append(run[k]);

                end = baseIdx;
            }
        }

        private static bool IsLtrChar(char c)
        {
            return (c >= '0' && c <= '9') ||
                   (c >= 'A' && c <= 'Z') ||
                   (c >= 'a' && c <= 'z') ||
                   IsArabicDigit(c);
        }

        private static bool IsRtlChar(char c)
        {
            if (IsCombiningMark(c) || IsArabicDigit(c))
                return false;

            return (c >= '\u0600' && c <= '\u06FF') ||
                   (c >= '\uFB50' && c <= '\uFDFF') ||
                   (c >= '\uFE70' && c <= '\uFEFF');
        }

        private static char MirrorBracketIfRtl(char c, bool isRtl)
        {
            if (!isRtl)
                return c;

            return c switch
            {
                '(' => ')',
                ')' => '(',
                '[' => ']',
                ']' => '[',
                _ => c
            };
        }
    }
}
