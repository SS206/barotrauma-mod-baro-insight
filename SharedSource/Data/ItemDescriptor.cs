using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace BaroInsight.Data;

public enum LineKind
{
    Neutral,
    Positive,
    Negative
}

public enum SectionGate
{
    /// <summary>常驻显示。</summary>
    Always,

    /// <summary>按住情境键（默认 Shift）才展开。</summary>
    ShiftHeld,

    /// <summary>仅在设置里开启模组信息后显示。</summary>
    Modding
}

public enum SectionPriority
{
    Effects = 0,
    Basic = 1,
    Crafting = 2,
    Requirements = 3,
    Modding = 4
}

public readonly struct InfoSegment
{
    public readonly string Text;
    public readonly LineKind Kind;

    public InfoSegment(string text, LineKind kind)
    {
        Text = text ?? string.Empty;
        Kind = kind;
    }
}

public sealed class InfoLine
{
    public string Label { get; }
    public IReadOnlyList<InfoSegment> Segments { get; }

    /// <summary>段与段之间的连接符，例如并列数值用「 + 」。</summary>
    public string Separator { get; }

    public InfoLine(string label, IReadOnlyList<InfoSegment> segments, string separator)
    {
        Label = label ?? string.Empty;
        Segments = segments;
        Separator = separator ?? ValueFormatter.ListSeparator;
    }

    public InfoLine(string label, string value, LineKind kind)
        : this(label, new[] { new InfoSegment(value, kind) }, ValueFormatter.ListSeparator)
    {
    }

    /// <summary>纯文本形式，供调试命令输出与去重比对使用。</summary>
    public string Value => string.Join(Separator, Segments.Select(s => s.Text).Where(t => !string.IsNullOrEmpty(t)));

    public string ToRichText()
    {
        string label = Sanitize(Label);
        var builder = new StringBuilder();

        for (int i = 0; i < Segments.Count; i++)
        {
            string text = Sanitize(Segments[i].Text);
            if (text.Length == 0) { continue; }

            // 分隔符也要单独着色：颜色区间按「‖color‖…‖end‖」前后文计算，
            // 若让 + 留在两段之间，渲染器会把它算进前一段的区间，变成和数值同色而看不清。
            if (builder.Length > 0)
            {
                builder.Append("‖color:").Append(BaroInsightStyle.NeutralColor).Append("‖")
                       .Append(Sanitize(Separator)).Append("‖end‖");
            }

            builder.Append("‖color:").Append(ColorOf(Segments[i].Kind)).Append("‖").Append(text).Append("‖end‖");
        }

        if (builder.Length == 0) { return "  " + label; }
        if (string.IsNullOrEmpty(label)) { return "  " + builder; }
        return "  " + label + Sanitize(Localization.Text("separator", ": ")) + builder;
    }

    private static string ColorOf(LineKind kind) => kind switch
    {
        LineKind.Positive => BaroInsightStyle.PositiveColor,
        LineKind.Negative => BaroInsightStyle.NegativeColor,
        _ => BaroInsightStyle.NeutralColor
    };

    // ‖ 是引擎的富文本定界符（必须保留），按它切分后靠奇偶配对标色；
    // 模组物品名/创伤名自带的 ‖color:...‖ / ‖end‖ 标记必须先剥离，避免被替换成 |color:...| 泄漏到界面。
    private static string Sanitize(string text) => Localization.StripRichText(text);
}

public sealed class InfoSection
{
    public string Title { get; }
    public SectionPriority Priority { get; }
    public SectionGate Gate { get; }
    public List<InfoLine> Lines { get; } = new List<InfoLine>();

    public InfoSection(string title, SectionPriority priority, SectionGate gate)
    {
        Title = title;
        Priority = priority;
        Gate = gate;
    }

    public bool IsEmpty => Lines.Count == 0;

    public void Add(string label, string value = "", LineKind kind = LineKind.Neutral)
    {
        if (string.IsNullOrWhiteSpace(label) && string.IsNullOrWhiteSpace(value)) { return; }
        AppendLine(new InfoLine(label, value, kind));
    }

    /// <summary>同一个标签下并列多个细项，各自带自己的配色。</summary>
    public void AddSegments(string label, IEnumerable<InfoSegment> segments, string? separator = null)
    {
        List<InfoSegment> list = segments.Where(s => !string.IsNullOrWhiteSpace(s.Text)).ToList();
        if (list.Count == 0) { return; }
        AppendLine(new InfoLine(label, list, separator ?? ValueFormatter.ListSeparator));
    }

    /// <summary>值留空时会整行跳过，用于条件性输出。</summary>
    public void AddIfNotEmpty(string label, string value, LineKind kind = LineKind.Neutral)
    {
        if (string.IsNullOrWhiteSpace(value)) { return; }
        Add(label, value, kind);
    }

    // 状态效果会挂到多个组件上（例如 Projectile 用 inheritstatuseffectsfrom 复制 MeleeWeapon 的整份效果列表），
    // 逐个组件各跑一次提取就会把同一段内容写两遍，这里按「标签 + 文本」整行去重。
    private void AppendLine(InfoLine line)
    {
        string key = line.Label + "\u0001" + line.Value;
        foreach (InfoLine existing in Lines)
        {
            if (existing.Label + "\u0001" + existing.Value == key) { return; }
        }
        Lines.Add(line);
    }
}

public sealed class ItemDescriptor
{
    public List<InfoSection> Sections { get; } = new List<InfoSection>();

    public InfoSection GetOrAddSection(string title, SectionPriority priority, SectionGate gate)
    {
        InfoSection? existing = Sections.FirstOrDefault(s => s.Title == title);
        if (existing != null) { return existing; }
        var created = new InfoSection(title, priority, gate);
        Sections.Add(created);
        return created;
    }

    public bool IsEmpty => Sections.All(s => s.IsEmpty);

    public int LineCount => Sections.Sum(s => s.Lines.Count);

    public IEnumerable<InfoSection> OrderedSections(bool showShift, bool showModding)
        => Sections
            .Where(s => !s.IsEmpty)
            .Where(s => IsVisible(s.Gate, showShift, showModding))
            .OrderBy(s => s.Priority);

    private static bool IsVisible(SectionGate gate, bool showShift, bool showModding) => gate switch
    {
        SectionGate.ShiftHeld => showShift,
        SectionGate.Modding => showModding,
        _ => true
    };
}

internal static class BaroInsightStyle
{
    public const string NeutralColor = "153,153,153,255";
    public const string PositiveColor = "96,222,146,255";
    public const string NegativeColor = "245,105,105,255";
    public const string HeaderColor = "228,217,167,255";
}
