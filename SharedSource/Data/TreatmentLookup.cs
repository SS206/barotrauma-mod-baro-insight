using System.Collections.Generic;
using Barotrauma;

namespace ItemInsight.Data;

/// <summary>
/// 治疗适用性的正向查询：物品能治哪些创伤、各自适配度多少。
///
/// 游戏把这份数据放在 ItemPrefab 的 private 字典里，只暴露「物品 + 某创伤 → 适配度」这种单向问法。
/// 因此要拿到某个物品的完整列表，只能遍历全部创伤逐一询问；原版 119 个，加了精神创伤约 437 个，
/// 每悬停一个医疗物品就扫一遍显然不划算。这里在首次查询时把整张表一次建好，之后按原型直接查。
/// </summary>
internal static class TreatmentLookup
{
    // 物品 → 它能治的创伤及适配度。空列表表示「查过，没有治疗数据」，避免反复回查。
    private static readonly Dictionary<ItemPrefab, List<(Identifier Id, float Suitability)>> index
        = new Dictionary<ItemPrefab, List<(Identifier, float)>>();

    // 只收录真有治疗数据的物品，未命中的不入表——绝大多数物品都不治病，全塞进去没有意义。
    private static readonly HashSet<ItemPrefab> built = new HashSet<ItemPrefab>();

    public static void Clear()
    {
        index.Clear();
        built.Clear();
    }

    /// <summary>这个物品能治疗的创伤（identifier 与适配度）。没有治疗数据时返回空列表。</summary>
    public static IReadOnlyList<(Identifier Id, float Suitability)> For(ItemPrefab? prefab)
    {
        if (prefab == null) { return Empty; }
        if (index.TryGetValue(prefab, out List<(Identifier, float)>? cached)) { return cached; }
        if (built.Contains(prefab)) { return Empty; }

        var found = new List<(Identifier, float)>();
        foreach (AfflictionPrefab affliction in AfflictionPrefab.Prefabs)
        {
            if (affliction == null) { continue; }

            float suitability = prefab.GetTreatmentSuitability(affliction.Identifier);
            if (suitability > 0f) { found.Add((affliction.Identifier, suitability)); }
        }

        if (found.Count == 0)
        {
            built.Add(prefab);
            return Empty;
        }

        index[prefab] = found;
        built.Add(prefab);
        return found;
    }

    private static readonly List<(Identifier Id, float Suitability)> Empty = new List<(Identifier, float)>();
}
