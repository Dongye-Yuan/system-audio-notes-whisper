using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SystemAudioLoopbackRecorder
{
    /// <summary>
    /// "旁听式重点笔记"规则引擎（MVP）
    /// 输入：一段转写文本（可以不完整/口语/脏）
    /// 输出：去重后的要点行（Markdown，加粗重点）
    /// </summary>
    public sealed class SkillNoteEngine
    {
        public LanguageMode Mode { get; set; } = LanguageMode.ChinesePrimary;
        
        // Category toggles (controlled by Preset)
        public bool EnableDefinitions { get; set; } = true;
        public bool EnableConclusions { get; set; } = true;
        public bool EnableNumbers { get; set; } = true;
        public bool EnableSteps { get; set; } = true;
        public bool EnableWarnings { get; set; } = true;
        public bool EnableActions { get; set; } = true;

        // Uncertainty sensitivity: Low / Medium / High (affects when we emit 【不确定】)
        public int UncertaintySensitivity { get; set; } = 1;
private readonly HashSet<string> _dedupe = new(StringComparer.Ordinal);

        // Simple patterns (Chinese-focused). Feel free to tune.
        private static readonly Regex RxDefinition =
            new(@"(?:(什么是|所谓|我们把|称为|定义为)\s*)(?<term>[\u4e00-\u9fa5A-Za-z0-9_\-]{2,30})(?:\s*(是|指|指的是|就是))(?<def>.{4,80})",
                RegexOptions.Compiled);

        private static readonly Regex RxConclusion =
            new(@"(?:(所以|因此|结论是|核心结论是|最终|总之|归根结底)[：:\s]*)?(?<concl>.*?(结论是|就是|意味着).{3,80}|.*?(所以|因此).{3,80})",
                RegexOptions.Compiled);

        private static readonly Regex RxAction =
            new(@"(?:(?:我们)?决定|定了|就这么定|下一步|待办|TODO|你来负责|我来负责|请你|麻烦你)[：:\s]*(?<a>.{3,120})",
                RegexOptions.Compiled);

        private static readonly Regex RxWarning =
            new(@"(?:(注意|提醒|千万不要|不要|小心|坑|尤其要注意)[：:\s]*)(?<w>.{3,80})",
                RegexOptions.Compiled);

        private static readonly Regex RxSteps =
            new(@"(?:(第一步|第二步|第三步|步骤|流程|做法|方法|通常我们会)[：:\s]*)(?<s>.{3,120})",
                RegexOptions.Compiled);

        private static readonly Regex RxNumbers =
            new(@"(?<n>(?:\d+(?:\.\d+)?\s*(?:%|倍|次|分钟|小时|天|周|月|年|个|条|万|亿)?)(?:\s*(?:到|~|—|-)\s*\d+(?:\.\d+)?)?)(?<ctx>.{0,30})",
                RegexOptions.Compiled);

        public IReadOnlyList<string> ProcessChunk(string text)
        {
            var lines = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) return lines;

            // Normalize whitespace
            var t = Regex.Replace(text, @"\s+", " ").Trim();

            // 1) Definitions
            if (EnableDefinitions)
            foreach (Match m in RxDefinition.Matches(t))
            {
                var term = m.Groups["term"].Value.Trim();
                var def = m.Groups["def"].Value.Trim().Trim('。', '.', '，', ',');
                if (term.Length >= 2 && def.Length >= 4)
                {
                    var line = $"- **{term}**：{def}";
                    AddLine(lines, line);
                }
            }

            // 2) Actions / decisions (meeting-friendly)
            if (EnableActions)
            {
                foreach (Match m in RxAction.Matches(t))
                {
                    var a = m.Groups["a"].Value.Trim().Trim('。', '.', '，', ',');
                    if (a.Length >= 4)
                    {
                        var line = $"- **行动/决定：{a}**";
                        AddLine(lines, line);
                    }
                }
            }

            // 2) Warnings
            if (EnableWarnings)
            foreach (Match m in RxWarning.Matches(t))
            {
                var w = m.Groups["w"].Value.Trim().Trim('。', '.', '，', ',');
                if (w.Length >= 4)
                {
                    var line = $"- **注意：{w}**";
                    AddLine(lines, line);
                }
            }

            // 3) Steps / methods
            if (EnableSteps)
            foreach (Match m in RxSteps.Matches(t))
            {
                var s = m.Groups["s"].Value.Trim().Trim('。', '.', '，', ',');
                if (s.Length >= 6)
                {
                    // bold common arrow separators or step keywords
                    var formatted = s
                        .Replace("->", "→")
                        .Replace("=>", "→");
                    // highlight arrows segment names loosely
                    var line = $"- 流程/方法：{BoldArrows(formatted)}";
                    AddLine(lines, line);
                }
            }

            // 4) Numbers & constraints
            if (EnableNumbers)
            foreach (Match m in RxNumbers.Matches(t))
            {
                var n = m.Groups["n"].Value.Trim();
                if (n.Length == 0) continue;
                var ctx = m.Groups["ctx"].Value.Trim();
                // Filter out years like 2024 in casual talk? keep anyway; user can tune.
                var line = $"- 关键数值：**{n}** {ctx}".TrimEnd();
                AddLine(lines, line);
            }

            // 5) Conclusions (very light; avoid hallucination by requiring explicit markers)
            if (EnableConclusions)
            {
                // We'll only add if explicit cue words appear.
                if (Regex.IsMatch(t, @"(结论是|核心结论|所以|因此|最终|总之)"))
                {
                    var concl = ExtractConclusionSentence(t);
                    if (!string.IsNullOrWhiteSpace(concl) && concl.Length >= 8)
                    {
                        var line2 = $"- **结论：{concl}**";
                        AddLine(lines, line2);
                    }
                }
            }
            // If the chunk looks messy (too many non-Chinese letters or very short), add uncertainty note
            if (LooksDirty(text))
            {
                AddLine(lines, "- 【不确定】本段转写可能不完整或含噪音，建议结合上下文复核。");
            }

            return lines;
        }

        private void AddLine(List<string> lines, string line)
        {
            if (_dedupe.Add(line))
                lines.Add(line);
        }

        private static string BoldArrows(string s)
        {
            // Bold segments split by arrows
            var parts = s.Split('→', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length >= 2 && parts.Length <= 6)
            {
                return string.Join(" → ", parts.Select(p => $"**{p}**"));
            }
            return s;
        }

        private static string ExtractConclusionSentence(string t)
        {
            // Try to take the clause after "结论是" or the last "所以/因此"
            var idx = t.LastIndexOf("结论是", StringComparison.Ordinal);
            if (idx >= 0)
            {
                var s = t[(idx + "结论是".Length)..].Trim('：', ':', ' ');
                return TrimToSentence(s);
            }
            idx = Math.Max(t.LastIndexOf("所以", StringComparison.Ordinal), t.LastIndexOf("因此", StringComparison.Ordinal));
            if (idx >= 0)
            {
                var s = t[idx..].Trim();
                return TrimToSentence(s);
            }
            return "";
        }

        private static string TrimToSentence(string s)
        {
            // stop at punctuation
            var stop = s.IndexOfAny(new[] { '。', '.', '！', '!', '？', '?', ';', '；' });
            if (stop > 0) s = s[..stop];
            return s.Trim();
        }

        private bool LooksDirty(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return false;
            var len = raw.Length;
            if (len < 20) return true;

            int letters = 0, chinese = 0, punct = 0;
            foreach (var c in raw)
            {
                if (char.IsLetter(c)) letters++;
                if (c >= 0x4e00 && c <= 0x9fa5) chinese++;
                if (char.IsPunctuation(c)) punct++;
            }

            // Mode-specific heuristics with sensitivity
            // UncertaintySensitivity: 0=Low (less likely to mark uncertain), 1=Medium, 2=High (more likely)
            double k = UncertaintySensitivity switch { 0 => 0.75, 2 => 1.25, _ => 1.0 };

            if (Mode == LanguageMode.ChinesePrimary)
            {
                if (chinese < len * (0.20 * k)) return true;
            }
            else if (Mode == LanguageMode.EnglishPrimary)
            {
                if (letters < len * (0.20 * k)) return true;
            }
            else // Mixed
            {
                if (letters < len * (0.10 * k) && chinese < len * (0.10 * k)) return true;
            }
if (punct > len * (0.30 * (UncertaintySensitivity == 2 ? 1.1 : 1.0))) return true;
            return false;
        }
    }
}
