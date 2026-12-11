using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Barotrauma;
using Barotrauma.Items.Components;

namespace ItemInsight.Data;

/// <summary>
/// 描述模型的缓存。
///
/// 实装物品改用 ConditionalWeakTable 按 Item 实例缓存（物品销毁自动 GC，零常驻泄漏），
/// 并以轻量实时指纹（耐久、品质、已装入子物品、关键运行时组件数值）作为失效依据，
/// 使插拔配件、装填弹药或模组动态修改属性后能在悬停时即时反映，且不增加非悬停物品开销。
/// </summary>
internal static class DescriptorCache
{
    private sealed class CachedEntry
    {
        public bool Modding { get; }
        public int Fingerprint { get; }
        public ItemDescriptor Descriptor { get; }

        public CachedEntry(bool modding, int fingerprint, ItemDescriptor descriptor)
        {
            Modding = modding;
            Fingerprint = fingerprint;
            Descriptor = descriptor;
        }
    }

    private static ConditionalWeakTable<Item, CachedEntry> instanceCache
        = new ConditionalWeakTable<Item, CachedEntry>();

    private static readonly Dictionary<(ItemPrefab, bool, bool), ItemDescriptor> prefabDescriptors
        = new Dictionary<(ItemPrefab, bool, bool), ItemDescriptor>();

    // 正常游戏里同时悬停过的原型数量有限，这个上限只防极端情况（例如一次性遍历全部物品）。
    private const int MaxEntries = 1024;

    /// <summary>
    /// 计算物品当前运行时状态的轻量指纹（零堆分配，仅遍历直接子物品与少数关键组件字段）。
    /// </summary>
    public static int ComputeFingerprint(Item? item)
    {
        if (item == null || item.Removed) { return 0; }

        var hash = new HashCode();
        hash.Add((int)item.ConditionPercentage);
        hash.Add(item.Quality);

        // 直接子物品（配件、弹匣、电池等）及其一层嵌套弹药：插拔或消耗变化都会改变指纹。
        if (item.OwnInventory != null)
        {
            foreach (Item contained in item.ContainedItems)
            {
                if (contained == null || contained.Removed) { continue; }
                hash.Add(contained.ID);
                hash.Add(contained.Prefab?.Identifier ?? Identifier.Empty);
                hash.Add((int)contained.ConditionPercentage);

                if (contained.OwnInventory != null)
                {
                    foreach (Item nested in contained.ContainedItems)
                    {
                        if (nested == null || nested.Removed) { continue; }
                        hash.Add(nested.Prefab?.Identifier ?? Identifier.Empty);
                        break;
                    }
                }
            }
        }

        // 关键运行时组件数值：覆盖模组脚本或 OnContained 动态修改武器/护甲字段的情形。
        RangedWeapon? ranged = item.GetComponent<RangedWeapon>();
        if (ranged != null)
        {
            hash.Add(MathF.Round(ranged.Spread, 2));
            hash.Add(MathF.Round(ranged.UnskilledSpread, 2));
            hash.Add(MathF.Round(ranged.Reload, 3));
            hash.Add(MathF.Round(ranged.LaunchImpulse, 2));
            hash.Add(MathF.Round(ranged.WeaponDamageModifier, 3));
            hash.Add(MathF.Round(ranged.Penetration, 3));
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

    public static ItemDescriptor? Get(Item item, bool modding)
    {
        if (item?.Prefab == null) { return null; }

        int fingerprint = ComputeFingerprint(item);
        if (instanceCache.TryGetValue(item, out CachedEntry? cached)
            && cached.Modding == modding
            && cached.Fingerprint == fingerprint)
        {
            return cached.Descriptor;
        }

        ItemDescriptor? descriptor = DescriptorBuilder.Build(item, modding);
        if (descriptor == null) { return null; }

        instanceCache.AddOrUpdate(item, new CachedEntry(modding, fingerprint, descriptor));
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
    }
}
