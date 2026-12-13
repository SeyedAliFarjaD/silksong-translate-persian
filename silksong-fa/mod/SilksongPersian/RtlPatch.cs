using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TMProOld;
using UnityEngine;
using UnityEngine.UI;

namespace SilksongPersian
{
    /// <summary>
    /// Enforces dynamic box-width-aware RTL wrapping, Right/TopRight alignment, normalized
    /// Persian font metrics, and natural RTL typewriter reveal animation across:
    ///   1. TMProOld (DialogueBox, inventory, shop, quests, journal, in-world text).
    ///   2. UnityEngine.UI.Text (legacy UI menus &amp; FixVerticalAlign).
    /// </summary>
    internal static class RtlPatch
    {
        private sealed class LogicalState
        {
            public string LogicalText;
            public string WrappedText;
            public float LastWidth;
            public float LastFontSize;
            public bool SkipWrap;
        }

        private static readonly ConditionalWeakTable<TMProOld.TMP_Text, LogicalState> TmProOldStates =
            new ConditionalWeakTable<TMProOld.TMP_Text, LogicalState>();

        private static readonly HashSet<int> NormalizedFontIds = new HashSet<int>();

        [ThreadStatic]
        private static bool _isMeasuring;

        private static readonly FieldInfo DialogueBoxTextMeshField =
            AccessTools.Field(typeof(DialogueBox), "textMesh");

        private static readonly FieldInfo IsPrintingTextField =
            AccessTools.Field(typeof(DialogueBox), "isPrintingText");

        private static readonly FieldInfo CurrentRevealSpeedField =
            AccessTools.Field(typeof(DialogueBox), "currentRevealSpeed");

        private static TMProOld.TMP_FontAsset _persianRegularFont;
        private static TMProOld.TMP_FontAsset _persianTitleFont;

        internal static TMProOld.TextAlignmentOptions ToRightAlignment(TMProOld.TextAlignmentOptions opt)
        {
            return opt switch
            {
                TMProOld.TextAlignmentOptions.TopLeft => TMProOld.TextAlignmentOptions.TopRight,
                TMProOld.TextAlignmentOptions.TopJustified => TMProOld.TextAlignmentOptions.TopRight,
                TMProOld.TextAlignmentOptions.Left => TMProOld.TextAlignmentOptions.Right,
                TMProOld.TextAlignmentOptions.Justified => TMProOld.TextAlignmentOptions.Right,
                TMProOld.TextAlignmentOptions.BottomLeft => TMProOld.TextAlignmentOptions.BottomRight,
                TMProOld.TextAlignmentOptions.BottomJustified => TMProOld.TextAlignmentOptions.BottomRight,
                TMProOld.TextAlignmentOptions.BaselineLeft => TMProOld.TextAlignmentOptions.BaselineRight,
                TMProOld.TextAlignmentOptions.BaselineJustified => TMProOld.TextAlignmentOptions.BaselineRight,
                TMProOld.TextAlignmentOptions.MidlineLeft => TMProOld.TextAlignmentOptions.MidlineRight,
                TMProOld.TextAlignmentOptions.MidlineJustified => TMProOld.TextAlignmentOptions.MidlineRight,
                TMProOld.TextAlignmentOptions.CaplineLeft => TMProOld.TextAlignmentOptions.CaplineRight,
                TMProOld.TextAlignmentOptions.CaplineJustified => TMProOld.TextAlignmentOptions.CaplineRight,
                _ => opt // Center, Top, Bottom, Midline, Baseline stay centered
            };
        }

        private static void NormalizeTmProOldFontMetrics(TMProOld.TMP_FontAsset asset)
        {
            if (asset == null) return;
            int id = asset.GetInstanceID();
            if (!NormalizedFontIds.Add(id)) return;

            var fi = asset.fontInfo;
            if (fi == null || fi.PointSize <= 0f) return;

            // Vazirmatn ships with 1.56x line height (ascender 2100 + descender 1100 over 2048 upm),
            // which inflates line spacing and ContentSizeFitter box heights compared to Perpetua (~1.15x).
            // Scaling to 0.88 and normalizing vertical metrics keeps glyphs crisp and boxes true-to-size.
            fi.Scale = 0.88f;
            fi.Ascender = fi.PointSize * 0.88f;
            fi.Descender = -fi.PointSize * 0.30f;
            fi.LineHeight = fi.PointSize * 1.18f;
            Plugin.Log.LogInfo($"Normalized TMProOld Persian font metrics: {asset.name} (pt={fi.PointSize}, scale={fi.Scale})");
        }

        /// <summary>
        /// Finds and normalizes all TMProOld Persian font assets in memory (loaded by CustomTranslation/CustomFont).
        /// Prefers the regular text font over the bold title font for body fallbacks.
        /// </summary>
        internal static void DiscoverTmProOldPersianFonts()
        {
            try
            {
                var assets = Resources.FindObjectsOfTypeAll<TMProOld.TMP_FontAsset>();
                foreach (var asset in assets)
                {
                    if (asset == null) continue;
                    var dict = asset.characterDictionary;
                    if (dict != null && (dict.ContainsKey(0xFE91) || dict.ContainsKey(0x0628) || dict.ContainsKey(0xFB8A)))
                    {
                        NormalizeTmProOldFontMetrics(asset);
                        bool isTitle = asset.name != null &&
                                       asset.name.IndexOf("title", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (isTitle)
                        {
                            if (_persianTitleFont == null) _persianTitleFont = asset;
                        }
                        else
                        {
                            if (_persianRegularFont == null) _persianRegularFont = asset;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Failed to search TMProOld font assets: {e.Message}");
            }
        }

        /// <summary>
        /// Ensures TMProOld components and TMP_Settings have the normalized Persian font registered as fallback.
        /// </summary>
        internal static void EnsureTmProOldFallback(TMProOld.TMP_Text textComponent)
        {
            if (_persianRegularFont == null || _persianTitleFont == null)
            {
                DiscoverTmProOldPersianFonts();
            }

            var primaryFallback = _persianRegularFont ?? _persianTitleFont;
            if (primaryFallback == null) return;

            try
            {
                var fallbacks = TMProOld.TMP_Settings.fallbackFontAssets;
                if (fallbacks != null && !fallbacks.Contains(primaryFallback))
                {
                    fallbacks.Add(primaryFallback);
                }
            }
            catch { }

            try
            {
                if (textComponent != null && textComponent.font != null &&
                    textComponent.font != _persianRegularFont && textComponent.font != _persianTitleFont)
                {
                    NormalizeTmProOldFontMetrics(_persianRegularFont);
                    NormalizeTmProOldFontMetrics(_persianTitleFont);

                    bool isTitleFont = textComponent.font.name != null &&
                                       textComponent.font.name.IndexOf("trajan", StringComparison.OrdinalIgnoreCase) >= 0;
                    var preferred = (isTitleFont && _persianTitleFont != null) ? _persianTitleFont : primaryFallback;

                    if (textComponent.font.fallbackFontAssets == null)
                    {
                        textComponent.font.fallbackFontAssets = new List<TMProOld.TMP_FontAsset>();
                    }
                    else
                    {
                        foreach (var existing in textComponent.font.fallbackFontAssets)
                        {
                            if (existing != null && existing.characterDictionary != null &&
                                (existing.characterDictionary.ContainsKey(0xFE91) || existing.characterDictionary.ContainsKey(0x0628)))
                            {
                                NormalizeTmProOldFontMetrics(existing);
                            }
                        }
                    }
                    if (!textComponent.font.fallbackFontAssets.Contains(preferred))
                    {
                        textComponent.font.fallbackFontAssets.Add(preferred);
                    }
                }
            }
            catch { }
        }

        private static float GetAvailableWidth(TMProOld.TMP_Text tc)
        {
            if (tc == null) return 0f;
            if (tc is TMProOld.TextMeshPro worldTmp)
            {
                var container = worldTmp.textContainer;
                if (container != null)
                {
                    Vector4 m = container.margins;
                    float cw = container.rect.width - m.x - m.z;
                    if (cw > 1f) return cw;
                }
            }
            if (tc.rectTransform != null)
            {
                Vector4 m = tc.margin;
                float rw = tc.rectTransform.rect.width - m.x - m.z;
                if (rw > 1f) return rw;
            }
            return 0f;
        }

        private static bool ShouldSkipDynamicWrap(TMProOld.TMP_Text tc)
        {
            if (tc == null) return true;
            if (!tc.enableWordWrapping) return true;
            if (tc.autoSizeTextContainer) return true;
            var fitter = tc.GetComponent<ContentSizeFitter>();
            if (fitter != null && fitter.horizontalFit != ContentSizeFitter.FitMode.Unconstrained) return true;
            return false;
        }

        internal static string FormatTmProOldForBox(
            TMProOld.TMP_Text tc,
            string logicalText,
            out float usedWidth,
            out float usedFontSize,
            bool forceWrap = false)
        {
            usedWidth = 0f;
            usedFontSize = tc != null ? tc.fontSize : 0f;
            if (string.IsNullOrEmpty(logicalText)) return logicalText;
            if (PersianText.HasPresentationForms(logicalText)) return logicalText;
            if (!PersianText.ContainsPersian(logicalText)) return logicalText;

            string normalized = PersianText.NormalizeBreaks(logicalText);

            if (tc == null || (!forceWrap && ShouldSkipDynamicWrap(tc)))
            {
                return PersianText.ReorderPreservingDelimiters(PersianText.ShapeLogical(normalized));
            }

            float availWidth = GetAvailableWidth(tc);
            if (availWidth <= 1f)
            {
                return PersianText.ReorderPreservingDelimiters(PersianText.ShapeLogical(normalized));
            }

            string shapedLogical = PersianText.ShapeLogical(normalized);

            TMProOld.TMP_TextInfo info = null;
            float savedFontSize = tc.fontSize;
            bool wasMeasuring = _isMeasuring;
            _isMeasuring = true;
            try
            {
                info = tc.GetTextInfo(shapedLogical);
            }
            catch
            {
                info = null;
            }
            finally
            {
                _isMeasuring = wasMeasuring;
                if (tc.enableAutoSizing && Math.Abs(tc.fontSize - savedFontSize) > 0.001f)
                {
                    tc.fontSize = savedFontSize;
                }
            }

            usedFontSize = tc.fontSize;

            if (info == null || info.lineCount <= 0 || info.characterInfo == null)
            {
                return PersianText.ReorderPreservingDelimiters(shapedLogical);
            }

            var lines = ExtractLinesFromTmProOld(shapedLogical, info);
            if (lines.Count == 0)
            {
                return PersianText.ReorderPreservingDelimiters(shapedLogical);
            }

            usedWidth = availWidth;

            string wrapped = PersianText.ReorderWrappedLines(lines);
            if (shapedLogical.EndsWith("\n", StringComparison.Ordinal) &&
                !wrapped.EndsWith("\n", StringComparison.Ordinal))
            {
                wrapped += "\n";
            }
            return wrapped;
        }

        private static List<string> ExtractLinesFromTmProOld(string source, TMProOld.TMP_TextInfo info)
        {
            var result = new List<string>(info.lineCount);
            int charCount = info.characterCount;

            for (int l = 0; l < info.lineCount; l++)
            {
                var line = info.lineInfo[l];
                if (line.characterCount <= 0 || line.firstCharacterIndex >= charCount)
                {
                    result.Add(string.Empty);
                    continue;
                }

                int startSrc = (l == 0) ? 0 : Math.Max(0, Math.Min(source.Length, info.characterInfo[line.firstCharacterIndex].index));
                int endSrc = source.Length;
                for (int next = l + 1; next < info.lineCount; next++)
                {
                    var nextLine = info.lineInfo[next];
                    if (nextLine.characterCount > 0 && nextLine.firstCharacterIndex < charCount)
                    {
                        endSrc = Math.Max(startSrc, Math.Min(source.Length, info.characterInfo[nextLine.firstCharacterIndex].index));
                        break;
                    }
                }

                if (endSrc <= startSrc)
                {
                    result.Add(string.Empty);
                    continue;
                }

                string slice = source.Substring(startSrc, endSrc - startSrc).Trim('\r', '\n', ' ');
                result.Add(slice);
            }

            return result;
        }

        private static void ApplyTmProOldAlignment(TMProOld.TMP_Text tc, string visualText)
        {
            if (tc == null) return;
            if (tc.GetComponentInParent<PromptMarker>() != null)
            {
                tc.alignment = TMProOld.TextAlignmentOptions.Center;
                return;
            }

            bool isMultiLine = !string.IsNullOrEmpty(visualText) && visualText.IndexOf('\n') >= 0;
            bool isTopParagraphBox = tc.enableWordWrapping &&
                (tc.alignment == TMProOld.TextAlignmentOptions.TopLeft ||
                 tc.alignment == TMProOld.TextAlignmentOptions.TopJustified);

            if (isMultiLine || isTopParagraphBox || tc.GetComponentInParent<DialogueBox>() != null)
            {
                tc.alignment = ToRightAlignment(tc.alignment);
            }
        }

        private static void ProcessTmProOldInput(TMProOld.TMP_Text tc, ref string value)
        {
            if (_isMeasuring || tc == null || string.IsNullOrEmpty(value)) return;

            if (tc.isRightToLeftText) tc.isRightToLeftText = false;

            if (!PersianText.ContainsPersian(value))
            {
                if (TmProOldStates.TryGetValue(tc, out var oldState))
                {
                    oldState.LogicalText = null;
                    oldState.WrappedText = null;
                }
                return;
            }

            EnsureTmProOldFallback(tc);

            if (PersianText.HasPresentationForms(value))
            {
                ApplyTmProOldAlignment(tc, value);
                return;
            }

            var state = TmProOldStates.GetOrCreateValue(tc);
            state.LogicalText = value;
            state.SkipWrap = ShouldSkipDynamicWrap(tc);

            string formatted = FormatTmProOldForBox(tc, value, out float w, out float fs);
            state.WrappedText = formatted;
            state.LastWidth = w;
            state.LastFontSize = fs;

            value = formatted;
            ApplyTmProOldAlignment(tc, formatted);
        }

        internal static void TmProOldGenerateTextMeshPrefix(TMProOld.TMP_Text __instance)
        {
            if (__instance != null && __instance.isRightToLeftText)
            {
                __instance.isRightToLeftText = false;
            }
        }

        internal static void TmProOldPreRenderPrefix(TMProOld.TMP_Text __instance)
        {
            if (_isMeasuring || __instance == null) return;
            if (__instance.isRightToLeftText) __instance.isRightToLeftText = false;
            if (!TmProOldStates.TryGetValue(__instance, out var state))
            {
                string cur = __instance.text;
                if (!string.IsNullOrEmpty(cur) && PersianText.ContainsPersian(cur) && !PersianText.HasPresentationForms(cur))
                {
                    string processed = cur;
                    ProcessTmProOldInput(__instance, ref processed);
                    if (!string.Equals(cur, processed, StringComparison.Ordinal))
                    {
                        bool wasMeasuringCur = _isMeasuring;
                        _isMeasuring = true;
                        try
                        {
                            __instance.text = processed;
                            ApplyTmProOldAlignment(__instance, processed);
                        }
                        finally
                        {
                            _isMeasuring = wasMeasuringCur;
                        }
                    }
                }
                return;
            }
            if (string.IsNullOrEmpty(state.LogicalText)) return;
            if (state.SkipWrap && !ShouldSkipDynamicWrap(__instance)) state.SkipWrap = false;
            if (state.SkipWrap || ShouldSkipDynamicWrap(__instance)) return;

            float availWidth = GetAvailableWidth(__instance);
            if (availWidth <= 1f) return;

            if (Math.Abs(availWidth - state.LastWidth) <= 1f &&
                Math.Abs(__instance.fontSize - state.LastFontSize) <= 0.01f)
            {
                return;
            }

            string rewrapped = FormatTmProOldForBox(__instance, state.LogicalText, out float w, out float fs);
            state.WrappedText = rewrapped;
            state.LastWidth = w;
            state.LastFontSize = fs;

            if (!string.Equals(__instance.text, rewrapped, StringComparison.Ordinal))
            {
                bool wasMeasuring = _isMeasuring;
                _isMeasuring = true;
                try
                {
                    __instance.text = rewrapped;
                    ApplyTmProOldAlignment(__instance, rewrapped);
                }
                finally
                {
                    _isMeasuring = wasMeasuring;
                }
            }
        }

        /// <summary>
        /// DialogueBox strips all &lt;...&gt; tags except &lt;page&gt; and &lt;hpage&gt;.
        /// Convert &lt;br&gt; and &lt;br/&gt; to \n before stripping so line breaks are preserved into DialogueLine.Text.
        /// </summary>
        internal static void DialogueBoxParseTextPrefix(ref string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (text.Contains("<br") || text.Contains("&lt;br"))
            {
                text = text.Replace("<br/>", "\n")
                           .Replace("<br />", "\n")
                           .Replace("<br>", "\n")
                           .Replace("&lt;br/&gt;", "\n")
                           .Replace("&lt;br /&gt;", "\n")
                           .Replace("&lt;br&gt;", "\n");
            }
            if (text.Contains("<align=") || text.Contains("</align>"))
            {
                text = text.Replace("<align=right>", "")
                           .Replace("<align=left>", "")
                           .Replace("</align>", "");
            }
        }

        /// <summary>
        /// When DialogueBox prepares lines via ShowShared:
        ///   1. Force TopRight alignment for Persian text.
        ///   2. Ensure normalized Persian fallback font is attached to DialogueBox.textMesh.
        ///   3. Dynamically wrap and reorder every DialogueLine against the actual DialogueBox width.
        /// </summary>
        internal static void DialogueBoxShowSharedPostfix(
            DialogueBox __instance,
            string text,
            ref List<DialogueBox.DialogueLine> lines)
        {
            if (__instance == null || string.IsNullOrEmpty(text)) return;

            if (!PersianText.ContainsPersian(text) && !PersianText.HasPresentationForms(text)) return;

            var tm = DialogueBoxTextMeshField?.GetValue(__instance) as TMProOld.TextMeshPro;
            if (tm == null) return;

            EnsureTmProOldFallback(tm);
            if (tm.isRightToLeftText) tm.isRightToLeftText = false;
            tm.alignment = TMProOld.TextAlignmentOptions.TopRight;

            if (lines == null) return;
            for (int i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                if (string.IsNullOrEmpty(line.Text)) continue;
                if (PersianText.ContainsPersian(line.Text) && !PersianText.HasPresentationForms(line.Text))
                {
                    line.Text = FormatTmProOldForBox(tm, line.Text, out _, out _, forceWrap: true);
                    lines[i] = line;
                }
            }
        }

        internal static void TmProOldSetTextPrefix(TMProOld.TMP_Text __instance, ref string value)
            => ProcessTmProOldInput(__instance, ref value);

        internal static void TmProOldSetTextStringPrefix(TMProOld.TMP_Text __instance, ref string text)
            => ProcessTmProOldInput(__instance, ref text);

        internal static void TmProOldSetRightToLeftPrefix(ref bool value)
        {
            if (value) value = false;
        }

        internal static void TmProOldSetAlignmentPrefix(TMProOld.TMP_Text __instance, ref TMProOld.TextAlignmentOptions value)
        {
            if (__instance == null) return;

            if (__instance.GetComponentInParent<PromptMarker>() != null)
            {
                value = TMProOld.TextAlignmentOptions.Center;
                return;
            }

            string txt = __instance.text;
            if (string.IsNullOrEmpty(txt)) return;

            if (PersianText.ContainsPersian(txt) || PersianText.HasPresentationForms(txt))
            {
                bool isMultiLine = txt.IndexOf('\n') >= 0 || txt.Contains("<br>");
                bool isTopParagraph = __instance.enableWordWrapping &&
                    (value == TMProOld.TextAlignmentOptions.TopLeft ||
                     value == TMProOld.TextAlignmentOptions.TopJustified);
                if (isMultiLine || isTopParagraph || __instance.GetComponentInParent<DialogueBox>() != null)
                {
                    value = ToRightAlignment(value);
                }
            }
        }

        // --- Legacy UnityEngine.UI.Text Support ---

        internal static void UiTextSetTextPrefix(Text __instance, ref string value)
        {
            if (__instance == null || string.IsNullOrEmpty(value)) return;
            if (PersianText.HasPresentationForms(value) || !PersianText.ContainsPersian(value)) return;

            string normalized = PersianText.NormalizeBreaks(value);

            var fitter = __instance.GetComponent<ContentSizeFitter>();
            bool canWrap = __instance.horizontalOverflow == HorizontalWrapMode.Wrap &&
                           (fitter == null || fitter.horizontalFit == ContentSizeFitter.FitMode.Unconstrained) &&
                           __instance.rectTransform != null &&
                           __instance.rectTransform.rect.width > 10f;

            if (!canWrap)
            {
                value = PersianText.ReorderPreservingDelimiters(PersianText.ShapeLogical(normalized));
                return;
            }

            string shapedLogical = PersianText.ShapeLogical(normalized);
            try
            {
                var gen = __instance.cachedTextGeneratorForLayout;
                var settings = __instance.GetGenerationSettings(__instance.rectTransform.rect.size);
                if (gen != null && gen.Populate(shapedLogical, settings) && gen.lineCount > 1)
                {
                    var lines = new List<string>(gen.lineCount);
                    var uiLines = gen.lines;
                    for (int i = 0; i < uiLines.Count; i++)
                    {
                        int start = uiLines[i].startCharIdx;
                        int end = (i + 1 < uiLines.Count) ? uiLines[i + 1].startCharIdx : shapedLogical.Length;
                        if (start >= shapedLogical.Length)
                        {
                            lines.Add(string.Empty);
                        }
                        else
                        {
                            end = Math.Min(end, shapedLogical.Length);
                            lines.Add(shapedLogical.Substring(start, end - start).Trim('\r', '\n', ' '));
                        }
                    }
                    value = PersianText.ReorderWrappedLines(lines);
                    __instance.alignment = ToRightTextAnchor(__instance.alignment);
                    return;
                }
            }
            catch { }

            value = PersianText.ReorderPreservingDelimiters(shapedLogical);
        }

        private static TextAnchor ToRightTextAnchor(TextAnchor anchor)
        {
            return anchor switch
            {
                TextAnchor.UpperLeft => TextAnchor.UpperRight,
                TextAnchor.MiddleLeft => TextAnchor.MiddleRight,
                TextAnchor.LowerLeft => TextAnchor.LowerRight,
                _ => anchor
            };
        }

        /// <summary>
        /// FixVerticalAlign sets lineSpacing = -0.33f on UnityEngine.UI.Text for English font baseline tweaks.
        /// On Persian text, negative line spacing crushes lines together. Keep neutral 1.0f spacing.
        /// </summary>
        internal static bool FixVerticalAlignPrefix(FixVerticalAlign __instance)
        {
            if (__instance == null) return true;
            var uiText = __instance.GetComponent<Text>();
            if (uiText == null || string.IsNullOrEmpty(uiText.text)) return true;

            if (PersianText.ContainsPersian(uiText.text) || PersianText.HasPresentationForms(uiText.text))
            {
                uiText.lineSpacing = 1.0f;
                return false;
            }
            return true;
        }

        internal static bool FixVerticalAlignKeymapPrefix(FixVerticalAlign __instance)
        {
            if (__instance == null) return true;
            var uiText = __instance.GetComponent<Text>();
            if (uiText == null || string.IsNullOrEmpty(uiText.text)) return true;

            if (PersianText.ContainsPersian(uiText.text) || PersianText.HasPresentationForms(uiText.text))
            {
                uiText.lineSpacing = 1.0f;
                return false;
            }
            return true;
        }

        // --- RTL Typewriter Animation for DialogueBox ---

        private static bool IsLtr(char c)
        {
            if (c >= 'A' && c <= 'Z') return true;
            if (c >= 'a' && c <= 'z') return true;
            if (c >= '0' && c <= '9') return true;
            if (c >= '\u06F0' && c <= '\u06F9') return true;
            if (c >= '\u0660' && c <= '\u0669') return true;
            return false;
        }

        private static void AddLineRevealOrder(TMProOld.TMP_TextInfo textInfo, int start, int end, List<int> order)
        {
            int i = end;
            while (i >= start)
            {
                char c = textInfo.characterInfo[i].character;
                if (IsLtr(c))
                {
                    int ltrEnd = i;
                    int ltrStart = i;
                    while (ltrStart - 1 >= start && IsLtr(textInfo.characterInfo[ltrStart - 1].character))
                    {
                        ltrStart--;
                    }
                    for (int k = ltrStart; k <= ltrEnd; k++)
                    {
                        if (textInfo.characterInfo[k].isVisible)
                            order.Add(k);
                    }
                    i = ltrStart - 1;
                }
                else
                {
                    if (textInfo.characterInfo[i].isVisible)
                        order.Add(i);
                    i--;
                }
            }
        }

        internal static bool DialogueBoxPrintTextPrefix(
            DialogueBox __instance,
            TMProOld.TMP_TextInfo textInfo,
            int pageIndex,
            ref IEnumerator __result)
        {
            if (__instance == null || textInfo == null) return true;

            var tm = DialogueBoxTextMeshField?.GetValue(__instance) as TMProOld.TextMeshPro;
            if (tm == null) return true;

            string txt = tm.text;
            if (string.IsNullOrEmpty(txt) || (!PersianText.ContainsPersian(txt) && !PersianText.HasPresentationForms(txt)))
            {
                return true;
            }

            __result = RtlPrintTextCoroutine(__instance, tm, textInfo, pageIndex);
            return false;
        }

        private static IEnumerator RtlPrintTextCoroutine(
            DialogueBox box,
            TMProOld.TextMeshPro textMesh,
            TMProOld.TMP_TextInfo textInfo,
            int pageIndex)
        {
            if (pageIndex < 0 || pageIndex >= textInfo.pageInfo.Length)
                yield break;

            var pageInfo = textInfo.pageInfo[pageIndex];

            IsPrintingTextField?.SetValue(box, true);

            textMesh.maxVisibleCharacters = int.MaxValue;
            textMesh.ForceMeshUpdate();
            textInfo = textMesh.textInfo;

            for (int i = pageInfo.firstCharacterIndex; i <= pageInfo.lastCharacterIndex && i < textInfo.characterCount; i++)
            {
                if (!textInfo.characterInfo[i].isVisible) continue;
                int matIndex = textInfo.characterInfo[i].materialReferenceIndex;
                int vIndex = textInfo.characterInfo[i].vertexIndex;
                if (matIndex >= textInfo.meshInfo.Length) continue;

                var colors = textInfo.meshInfo[matIndex].colors32;
                if (colors == null || vIndex + 3 >= colors.Length) continue;

                colors[vIndex + 0].a = 0;
                colors[vIndex + 1].a = 0;
                colors[vIndex + 2].a = 0;
                colors[vIndex + 3].a = 0;
            }
            textMesh.UpdateVertexData(TMProOld.TMP_VertexDataUpdateFlags.Colors32);

            List<int> revealOrder = new List<int>();
            for (int l = 0; l < textInfo.lineCount; l++)
            {
                var line = textInfo.lineInfo[l];
                int start = Math.Max(line.firstCharacterIndex, pageInfo.firstCharacterIndex);
                int end = Math.Min(line.lastCharacterIndex, pageInfo.lastCharacterIndex);
                if (start > end) continue;

                if (textInfo.characterInfo[start].pageNumber + 1 != textMesh.pageToDisplay) continue;

                AddLineRevealOrder(textInfo, start, end, revealOrder);
            }

            if (revealOrder.Count > 0 && !CheatManager.IsTextPrintSkipEnabled)
            {
                float progress = 0f;
                int revealed = 0;

                while (revealed < revealOrder.Count)
                {
                    yield return null;

                    float speed = 30f;
                    if (CurrentRevealSpeedField != null)
                    {
                        speed = (float)CurrentRevealSpeedField.GetValue(box);
                    }

                    progress += speed * Time.deltaTime;
                    int target = Mathf.Min(Mathf.RoundToInt(progress), revealOrder.Count);

                    while (revealed < target)
                    {
                        int charIdx = revealOrder[revealed];
                        int matIndex = textInfo.characterInfo[charIdx].materialReferenceIndex;
                        int vIndex = textInfo.characterInfo[charIdx].vertexIndex;

                        if (matIndex < textInfo.meshInfo.Length)
                        {
                            var colors = textInfo.meshInfo[matIndex].colors32;
                            if (colors != null && vIndex + 3 < colors.Length)
                            {
                                colors[vIndex + 0].a = 255;
                                colors[vIndex + 1].a = 255;
                                colors[vIndex + 2].a = 255;
                                colors[vIndex + 3].a = 255;
                            }
                        }
                        revealed++;
                    }

                    textMesh.UpdateVertexData(TMProOld.TMP_VertexDataUpdateFlags.Colors32);
                }
            }

            for (int i = pageInfo.firstCharacterIndex; i <= pageInfo.lastCharacterIndex && i < textInfo.characterCount; i++)
            {
                if (!textInfo.characterInfo[i].isVisible) continue;
                int matIndex = textInfo.characterInfo[i].materialReferenceIndex;
                int vIndex = textInfo.characterInfo[i].vertexIndex;
                if (matIndex >= textInfo.meshInfo.Length) continue;

                var colors = textInfo.meshInfo[matIndex].colors32;
                if (colors == null || vIndex + 3 >= colors.Length) continue;

                colors[vIndex + 0].a = 255;
                colors[vIndex + 1].a = 255;
                colors[vIndex + 2].a = 255;
                colors[vIndex + 3].a = 255;
            }
            textMesh.UpdateVertexData(TMProOld.TMP_VertexDataUpdateFlags.Colors32);

            IsPrintingTextField?.SetValue(box, false);
        }
    }
}
