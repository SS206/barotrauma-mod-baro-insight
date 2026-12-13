using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Barotrauma;
using Barotrauma.Items.Components;

namespace BaroInsight.Data;

/// <summary>原型缓存静态预览，实例缓存仅在显示所依赖的数据相同时复用。</summary>
internal static class DescriptorCache
{
    private sealed record CachedEntry(bool Modding, int Fingerprint, RuntimeItemSnapshot? Snapshot, ItemDescriptor Descriptor)
    {
        public bool Matches(bool modding, int fingerprint, RuntimeItemSnapshot? snapshot)
            => Modding == modding && Fingerprint == fingerprint &&
                (Snapshot == null ? snapshot == null : Snapshot.Matches(snapshot));
    }

    private static ConditionalWeakTable<Item, CachedEntry> instanceCache
        = new ConditionalWeakTable<Item, CachedEntry>();

    private static readonly Dictionary<(ItemPrefab, bool, bool), ItemDescriptor> prefabDescriptors
        = new Dictionary<(ItemPrefab, bool, bool), ItemDescriptor>();

    // 正常游戏里同时悬停过的原型数量有限，这个上限只防极端情况（例如一次性遍历全部物品）。
    private const int MaxEntries = 1024;

    // 非预览行仍依赖品质、容器内容等通用状态。远程组件的所有展示字段由快照比较。
    private static int ComputeFingerprint(Item item)
    {
        var hash = new HashCode();
        hash.Add((int)item.ConditionPercentage);
        hash.Add(item.Quality);
        foreach (var child in item.ContainedItems)
        {
            if (child == null || child.Removed) { continue; }
            hash.Add(child.ID);
            hash.Add(child.Prefab.Identifier);
            hash.Add((int)child.ConditionPercentage);
            foreach (var nested in child.ContainedItems)
            {
                if (nested == null || nested.Removed) { continue; }
                hash.Add(nested.Prefab.Identifier);
                break;
            }
        }

        Turret? turret = item.GetComponent<Turret>();
        if (turret != null)
        {
            hash.Add(MathF.Round(turret.Spread, 2));
            hash.Add(MathF.Round(turret.Reload, 3));
            hash.Add(MathF.Round(turret.DamageMultiplier, 3));
        }

        Wearable? wearable = item.GetComponent<Wearable>();
        if (wearable != null)
        {
            hash.Add(MathF.Round(wearable.PressureProtection, 1));
        }

        return hash.ToHashCode();
    }

    // 直接与上次生成提示时的快照比较，避免首次轮询吞掉已经发生的变更。
    public static bool NeedsRefresh(Item item, bool modding)
        => !instanceCache.TryGetValue(item, out var previous) ||
           !previous.Matches(modding, ComputeFingerprint(item), RuntimeItemReader.Capture(item));

    public static ItemDescriptor? Get(Item item, bool modding)
    {
        if (item?.Prefab == null || item.Removed) { return null; }

        int fingerprint = ComputeFingerprint(item);
        var snapshot = RuntimeItemReader.Capture(item);
        if (instanceCache.TryGetValue(item, out var cached) && cached.Matches(modding, fingerprint, snapshot))
        {
            return cached.Descriptor;
        }

        var descriptor = DescriptorBuilder.Build(item, modding, snapshot);
        if (descriptor == null) { return null; }
        instanceCache.AddOrUpdate(item, new CachedEntry(modding, fingerprint, snapshot, descriptor));
        return descriptor;
    }

    /// <summary>商店/制作台用：只有 ItemPrefab、没有实例，因此与状况无关，也不看实例覆盖。</summary>
    public static ItemDescriptor? GetForPrefab(ItemPrefab? prefab, bool modding, bool includeWearableDefense = false)
    {
        if (prefab == null) { return null; }

        (ItemPrefab, bool, bool) key = (prefab, modding, includeWearableDefense);
        if (prefabDescriptors.TryGetValue(key, out ItemDescriptor? cached)) { return cached; }

        ItemDescriptor? descriptor = DescriptorBuilder.BuildForPrefab(prefab, modding, includeWearableDefense);
        if (descriptor == null) { return null; }

        if (prefabDescriptors.Count >= MaxEntries) { prefabDescriptors.Clear(); }
        prefabDescriptors[key] = descriptor;
        return descriptor;
    }

    public static void Clear()
    {
        instanceCache = new ConditionalWeakTable<Item, CachedEntry>();
        prefabDescriptors.Clear();
        RuntimeItemReader.Clear();
    }
}
