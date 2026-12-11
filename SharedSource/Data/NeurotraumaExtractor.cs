using System.Collections.Generic;
using Barotrauma;

namespace ItemInsight.Data;

/// <summary>
/// 把精神创伤的物品效果表翻译成提示行。
///
/// 表里只记录了「施加 / 移除某个状态」这一层事实，颜色一律按状态本身的性质推导：
/// 施加有益状态、清除有害状态算收益；施加有害状态、清除有益状态算代价。
/// 这样新增条目时不必逐条判断配色，也不会因为模组改了某个状态的 isbuff 而与实际脱节。
/// </summary>
internal static class NeurotraumaExtractor
{
    public static void Extract(ItemPrefab? prefab, ItemDescriptor descriptor)
    {
        if (prefab == null) { return; }
        if (!NeurotraumaProfile.IsActive) { return; }
        if (!NeurotraumaProfile.TryGet(prefab.Identifier.Value, out ScriptRow[] rows)) { return; }
        if (rows.Length == 0) { return; }

        InfoSection effects = descriptor.GetOrAddSection(
            Localization.Section("effects"), SectionPriority.Effects, SectionGate.Always);

        foreach (ScriptRow row in rows)
        {
            List<InfoSegment> segments = BuildSegments(row.Tokens);
            if (segments.Count == 0) { continue; }
            effects.AddSegments(Localization.Text(row.LabelKey), segments);
        }
    }

    private static List<InfoSegment> BuildSegments(ScriptToken[] tokens)
    {
        var segments = new List<InfoSegment>(tokens.Length);
        foreach (ScriptToken token in tokens)
        {
            string text = token.Kind == ScriptTokenKind.Literal
                ? Localization.Text(token.Key)
                : DescribeAffliction(token);

            if (string.IsNullOrWhiteSpace(text)) { continue; }
            segments.Add(new InfoSegment(text, ResolveTone(token)));
        }
        return segments;
    }

    private static string DescribeAffliction(ScriptToken token)
    {
        string name = Localization.Affliction(token.Key.ToIdentifier());

        // 方向盘在动词里，数值就不再带正负号，避免出现「施加 出血 +15」这种双重表达。
        // 隔着动词前缀的裸条目（器官摘取与移植的结果清单）直接写「肝脏损伤 100」。
        string verb = string.IsNullOrEmpty(token.VerbKey) ? string.Empty : Localization.Text(token.VerbKey);
        string amount = token.Low <= 0f && token.High <= 0f
            ? string.Empty
            : " " + ValueFormatter.Range(ValueFormatter.Number(token.Low), ValueFormatter.Number(token.High));

        return (verb.Length > 0 ? verb + " " : string.Empty) + name + amount;
    }

    private static LineKind ResolveTone(ScriptToken token)
    {
        if (token.ForceTone) { return token.Tone; }

        if (!NeurotraumaProfile.TryGetIsBuff(token.Key, out bool isBuff)) { return LineKind.Neutral; }

        // 施加有益 / 清除有害是收益；施加有害 / 清除有益是代价。
        bool beneficial = token.Remove ? !isBuff : isBuff;
        return beneficial ? LineKind.Positive : LineKind.Negative;
    }
}
