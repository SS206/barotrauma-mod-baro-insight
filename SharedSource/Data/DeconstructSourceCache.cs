using System.Collections.Generic;
using System.Linq;
using Barotrauma;

namespace BaroInsight.Data;

/// <summary>
/// 「这个物品能从哪里拆出来」的反向索引。游戏只有正向数据：每个原型声明自己拆解产出什么，
/// 没有谁拆得出我的表，所以首次查询时遍历一遍全部原型并缓存。
/// </summary>
internal static class DeconstructSourceCache
{
    private const int MaxSources = 6;

    private static Dictionary<Identifier, List<string>>? index;

    public static void Clear() => index = null;

    public static IReadOnlyList<string> For(Identifier identifier)
    {
        index ??= Build();
        return index.TryGetValue(identifier, out List<string>? sources) ? sources : new List<string>();
    }

    private static Dictionary<Identifier, List<string>> Build()
    {
        var map = new Dictionary<Identifier, List<string>>();

        foreach (ItemPrefab prefab in ItemPrefab.Prefabs)
        {
            if (prefab == null || !prefab.AllowDeconstruct || prefab.DeconstructItems.IsDefaultOrEmpty) { continue; }

            string name = Localization.StripRichText(prefab.Name?.Value).Trim();
            if (string.IsNullOrWhiteSpace(name)) { name = prefab.Identifier.Value; }

            foreach (DeconstructItem output in prefab.DeconstructItems)
            {
                if (output.ItemIdentifier.IsEmpty) { continue; }

                if (!map.TryGetValue(output.ItemIdentifier, out List<string>? list))
                {
                    list = new List<string>();
                    map[output.ItemIdentifier] = list;
                }
                if (!list.Contains(name)) { list.Add(name); }
            }
        }

        foreach (List<string> list in map.Values)
        {
            list.Sort();
        }
        return map;
    }

    /// <summary>超出上限时补省略号，避免货架动辄列出十几条来源。</summary>
    public static string Describe(IReadOnlyList<string> sources)
    {
        if (sources.Count == 0) { return string.Empty; }
        if (sources.Count <= MaxSources) { return string.Join(ValueFormatter.ListSeparator, sources); }

        return string.Join(ValueFormatter.ListSeparator, sources.Take(MaxSources)) + " ...";
    }
}
