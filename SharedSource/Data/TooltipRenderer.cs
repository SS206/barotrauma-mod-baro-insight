using System.Collections.Generic;
using System.Linq;
using System.Text;
using Barotrauma;

namespace ItemInsight.Data;

internal static class TooltipRenderer
{
    private const int DefaultMaxLines = 24;

    /// <summary>
    /// 缓存的是「按段落切好的渲染结果」，不是最终字符串。
    /// 最终字符串依赖原版提示做去重，每次都得重新拼；但每行的富文本（含颜色标记）只与描述模型和两个显示开关有关，
    /// 而 ToRichText 每行要分配四次字符串，缓存这一层才是有意义的部分。
    /// </summary>
    private sealed class RenderedLine
    {
        /// <summary>用于与原版提示逐行比对的规范化文本。</summary>
        public string Key { get; }

        public string RichText { get; }

        public RenderedLine(string key, string richText)
        {
            Key = key;
            RichText = richText;
        }
    }

    private sealed class RenderedSection
    {
        public string Title { get; }
        public List<RenderedLine> Lines { get; } = new List<RenderedLine>();

        public RenderedSection(string title) => Title = title;
    }

    private static readonly Dictionary<(ItemDescriptor, bool, bool), List<RenderedSection>> sectionCache
        = new Dictionary<(ItemDescriptor, bool, bool), List<RenderedSection>>();

    // 描述模型本身已经按「原型 + 状况百分比」缓存，这里的上限只是兜底。
    private const int MaxCachedDescriptors = 256;

    public static void ClearCache() => sectionCache.Clear();

    public static LocalizedString Append(LocalizedString existing, ItemDescriptor descriptor, bool deduplicate, bool showShift, bool showModding, int maxLines = DefaultMaxLines)
    {
        if (descriptor == null || descriptor.IsEmpty) { return existing; }

        List<RenderedSection> sections = GetSections(descriptor, showShift, showModding);
        if (sections.Count == 0) { return existing; }

        HashSet<string>? seen = deduplicate ? CollectExistingKeys(existing) : null;

        var builder = new StringBuilder();
        int written = 0;
        int dropped = 0;

        foreach (RenderedSection section in sections)
        {
            var sectionLines = new List<string>();
            foreach (RenderedLine line in section.Lines)
            {
                // 先去重再判上限，否则被去重丢掉的行也会计入“另有 N 项”。
                if (seen != null && seen.Contains(line.Key)) { continue; }
                if (written >= maxLines) { dropped++; continue; }
                sectionLines.Add(line.RichText);
                written++;
            }
            if (sectionLines.Count == 0) { continue; }

            if (builder.Length > 0) { builder.Append('\n'); }
            builder.Append("‖color:").Append(ItemInsightStyle.HeaderColor).Append("‖-- ").Append(section.Title).Append(" --‖end‖");
            foreach (string sectionLine in sectionLines)
            {
                builder.Append('\n').Append(sectionLine);
            }
        }

        if (builder.Length == 0) { return existing; }

        if (dropped > 0)
        {
            builder.Append('\n')
                   .Append("  ‖color:").Append(ItemInsightStyle.NeutralColor).Append("‖")
                   .Append(Localization.Format("morelines", "(+[count] more, see iteminfo.dump)", ("count", ValueFormatter.Number(dropped))))
                   .Append("‖end‖");
        }

        // [Shift] 更多… 的提示由原版在调用钩子前就加好了，这里不能再加一遍。
        return existing + "\n" + builder;
    }

    private static List<RenderedSection> GetSections(ItemDescriptor descriptor, bool showShift, bool showModding)
    {
        (ItemDescriptor, bool, bool) key = (descriptor, showShift, showModding);
        if (sectionCache.TryGetValue(key, out List<RenderedSection>? cached)) { return cached; }

        var sections = new List<RenderedSection>();
        foreach (InfoSection section in descriptor.OrderedSections(showShift, showModding))
        {
            var rendered = new RenderedSection(section.Title);
            foreach (InfoLine line in section.Lines)
            {
                rendered.Lines.Add(new RenderedLine(Normalize(line.Label + " " + line.Value), line.ToRichText()));
            }
            if (rendered.Lines.Count > 0) { sections.Add(rendered); }
        }

        if (sectionCache.Count >= MaxCachedDescriptors) { sectionCache.Clear(); }
        sectionCache[key] = sections;
        return sections;
    }

    // 原版提示混着颜色标记，先剥离再按行比对。原版用的是「+10% 出血抗性」这类句式，
    // 本模组用的是「出血 -4」，两者本来就不会逐字相同，所以这里只挡住完全重复的行。
    private static HashSet<string> CollectExistingKeys(LocalizedString existing)
    {
        var keys = new HashSet<string>();
        if (existing == null) { return keys; }

        foreach (string rawLine in Strip(existing.Value).Split('\n'))
        {
            string normalized = Normalize(rawLine);
            if (normalized.Length > 0) { keys.Add(normalized); }
        }
        return keys;
    }

    private static string Strip(string text)
    {
        if (string.IsNullOrEmpty(text)) { return string.Empty; }

        var builder = new StringBuilder(text.Length);
        bool inTag = false;
        foreach (char c in text)
        {
            if (c == '‖') { inTag = !inTag; continue; }
            if (!inTag) { builder.Append(c); }
        }
        return builder.ToString();
    }

    private static string Normalize(string line)
    {
        if (string.IsNullOrEmpty(line)) { return string.Empty; }

        var builder = new StringBuilder(line.Length);
        bool lastWasSpace = false;
        foreach (char c in line)
        {
            if (char.IsWhiteSpace(c))
            {
                if (!lastWasSpace && builder.Length > 0) { builder.Append(' '); }
                lastWasSpace = true;
                continue;
            }
            builder.Append(c);
            lastWasSpace = false;
        }
        return builder.ToString().Trim().ToLowerInvariant();
    }
}
