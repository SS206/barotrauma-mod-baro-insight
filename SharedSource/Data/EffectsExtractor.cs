using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Barotrauma;
using Barotrauma.Items.Components;

namespace BaroInsight.Data;

/// <summary>
/// 把状态效果翻译成玩家关心的结果：治疗、增益、副作用、伤害、爆炸、解锁配方。
/// target / actiontype 这类触发方式属于技术细节，只保留在模组信息段落里。
/// </summary>
internal static class EffectsExtractor
{
    private enum EffectCategory
    {
        Heal,
        Buff,
        SideEffect,
        Other
    }

    private sealed class ExplosionEntry
    {
        public float RangePixels { get; }
        public AttackInfo Attack { get; }
        public float EmpStrength { get; set; }

        public ExplosionEntry(float rangePixels, AttackInfo attack, float empStrength)
        {
            RangePixels = rangePixels;
            Attack = attack;
            EmpStrength = empStrength;
        }

        public bool HasEffect => Attack.HasDamage || Attack.StructureDamage > 0f || Attack.ItemDamage > 0f || EmpStrength > 0f;
    }

    // 状态效果里的属性大多是内部状态，只有这几类玩家能直接感知到。
    private static readonly Dictionary<string, string> playerPropertyFields = new Dictionary<string, string>
    {
        ["condition"] = "condition",
        ["oxygenavailable"] = "oxygen",
        ["speedmultiplier"] = "speed",
        ["healthmultiplier"] = "health",
        ["pressureprotection"] = "pressure",
        ["skillrequirementmultiplier"] = "skillreq",
        ["reload"] = "reload",
        ["charge"] = "charge",
        ["voltage"] = "voltage",
        ["closingspeed"] = "closingspeed",
        ["obstructvisionamount"] = "obstructvision",
    };

    /// <summary>
    /// 无实例时（商店、制作台列表）直接从原型 XML 的组件子元素提取 StatusEffect。
    /// </summary>
    public static void ExtractFromElement(ItemPrefab prefab, ContentXElement config, ItemDescriptor descriptor)
    {
        var results = new BranchCollector();
        var unlocks = new List<string>();
        var explosions = new List<ExplosionEntry>();
        bool isAmmoBox = AmmoBox.IsAmmoBox(prefab);

        foreach (ContentXElement componentElement in config.Elements())
        {
            foreach (ContentXElement effectElement in componentElement.GetChildElements("StatusEffect"))
            {
                string typeText = effectElement.GetAttributeString("type", "Always") ?? "Always";
                string branch = typeText.ToLowerInvariant();
                float duration = effectElement.GetAttributeFloat("duration", 0f);
                string durationSuffix = duration > 0f ? " x " + ValueFormatter.Seconds(duration) : string.Empty;

                foreach (ContentXElement reduce in effectElement.GetChildElements("ReduceAffliction"))
                {
                    Identifier id = reduce.GetAttributeIdentifier("identifier",
                        reduce.GetAttributeIdentifier("type", Identifier.Empty));
                    float amount = reduce.GetAttributeFloat("amount",
                        reduce.GetAttributeFloat("strength", 0f));
                    if (id.IsEmpty || amount <= 0f) { continue; }

                    results.Add(branch, EffectCategory.Heal, new InfoSegment(
                        Localization.Affliction(id) + " -" + ValueFormatter.Number(amount) + durationSuffix,
                        LineKind.Positive));
                }

                foreach (ContentXElement affliction in effectElement.GetChildElements("Affliction"))
                {
                    Identifier id = affliction.GetAttributeIdentifier("identifier", Identifier.Empty);
                    float strength = affliction.GetAttributeFloat("strength",
                        affliction.GetAttributeFloat("amount", 0f));
                    if (id.IsEmpty || strength <= 0f) { continue; }

                    float probability = affliction.GetAttributeFloat("probability", 1f);
                    bool isBuff = AfflictionPrefab.Prefabs.TryGet(id, out AfflictionPrefab? affPrefab)
                        && affPrefab != null && affPrefab.IsBuff;

                    string text = Localization.Affliction(id) + " " + ValueFormatter.Signed(strength);
                    if (probability > 0f && probability < 0.999f)
                    {
                        text += ValueFormatter.Note(ValueFormatter.Percent(probability));
                    }
                    results.Add(branch,
                        isBuff ? EffectCategory.Buff : EffectCategory.SideEffect,
                        new InfoSegment(text, isBuff ? LineKind.Positive : LineKind.Negative));
                }

                foreach (XAttribute attr in effectElement.Attributes())
                {
                    string attrName = attr.Name.LocalName.ToLowerInvariant();
                    if (!playerPropertyFields.TryGetValue(attrName, out string? field)) { continue; }
                    if (!ShouldShowXmlProperty(isAmmoBox, typeText, effectElement, field, attr.Value)) { continue; }

                    string formatted = FormatProperty(field, attr.Value);
                    if (string.IsNullOrEmpty(formatted)) { continue; }
                    results.Add(branch, EffectCategory.Other, new InfoSegment(Localization.Field(field) + " " + formatted, LineKind.Neutral));
                }

                Identifier[] recipeIds = effectElement.GetAttributeIdentifierArray("unlockrecipes", Array.Empty<Identifier>());
                if (recipeIds.Length == 0) { recipeIds = effectElement.GetAttributeIdentifierArray("unlockrecipe", Array.Empty<Identifier>()); }
                foreach (Identifier recipe in recipeIds)
                {
                    if (!recipe.IsEmpty) { unlocks.Add(Localization.Item(recipe)); }
                }

                foreach (ContentXElement explosionElement in effectElement.GetChildElements("Explosion"))
                {
                    ExplosionEntry entry = ParseExplosionElement(explosionElement);
                    if (entry.HasEffect) { explosions.Add(entry); }
                }
            }
        }

        List<(string Label, List<InfoSegment> Segments)> flushed = results.Flush().ToList();
        if (flushed.Count == 0 && unlocks.Count == 0 && explosions.Count == 0) { return; }

        InfoSection effects = descriptor.GetOrAddSection(
            Localization.Section("effects"), SectionPriority.Effects, SectionGate.Always);

        foreach ((string label, List<InfoSegment> segments) in flushed)
        {
            effects.AddSegments(label, segments);
        }

        if (unlocks.Count > 0)
        {
            effects.AddSegments(Localization.Field("unlock"),
                unlocks.Distinct().Select(u => new InfoSegment(u, LineKind.Positive)));
        }

        EmitExplosions(effects, explosions);
    }

    public static void Extract(ItemComponent component, ItemDescriptor descriptor)
    {
        InfoSection effects = descriptor.GetOrAddSection(
            Localization.Section("effects"), SectionPriority.Effects, SectionGate.Always);

        var results = new BranchCollector();
        var unlocks = new List<string>();
        var explosions = new List<ExplosionEntry>();

        foreach (StatusEffect effect in component.GetAllStatusEffects())
        {
            string branch = Branch(effect);

            foreach ((Identifier id, float amount) in effect.ReduceAffliction)
            {
                results.Add(branch, EffectCategory.Heal, new InfoSegment(
                    Localization.Affliction(id) + " -" + ValueFormatter.Number(amount) + DurationSuffix(effect),
                    LineKind.Positive));
            }

            foreach (Affliction affliction in effect.Afflictions)
            {
                if (affliction?.Prefab == null || affliction.Strength <= 0f) { continue; }
                bool isBuff = affliction.Prefab.IsBuff;
                results.Add(branch,
                    isBuff ? EffectCategory.Buff : EffectCategory.SideEffect,
                    new InfoSegment(DescribeAffliction(affliction), isBuff ? LineKind.Positive : LineKind.Negative));
            }

            foreach ((Identifier propertyName, object value) in effect.PropertyEffects)
            {
                if (!playerPropertyFields.TryGetValue(propertyName.Value.ToLowerInvariant(), out string? field)) { continue; }
                if (!ShouldShowProperty(component, effect, field, value)) { continue; }

                string formatted = FormatProperty(field, value);
                if (string.IsNullOrEmpty(formatted)) { continue; }
                results.Add(branch, EffectCategory.Other, new InfoSegment(Localization.Field(field) + " " + formatted, LineKind.Neutral));
            }

            foreach (Identifier recipe in effect.UnlockRecipes)
            {
                unlocks.Add(Localization.Item(recipe));
            }

            foreach (Explosion explosion in effect.Explosions)
            {
                ExplosionEntry entry = ParseExplosion(explosion);
                if (entry.HasEffect) { explosions.Add(entry); }
            }
        }

        foreach ((string label, List<InfoSegment> segments) in results.Flush())
        {
            effects.AddSegments(label, segments);
        }

        if (unlocks.Count > 0)
        {
            effects.AddSegments(Localization.Field("unlock"),
                unlocks.Distinct().Select(u => new InfoSegment(u, LineKind.Positive)));
        }

        EmitExplosions(effects, explosions);
    }

    private static bool ShouldShowXmlProperty(bool isAmmoBox, string typeText, ContentXElement effectElement, string field, string rawValue)
    {
        if (field != "condition") { return true; }
        if (!string.Equals(typeText, "OnUse", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(typeText, "OnSecondaryUse", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string target = effectElement.GetAttributeString("target", string.Empty) ?? string.Empty;
        if (target.IndexOf("this", StringComparison.OrdinalIgnoreCase) < 0) { return false; }
        if (isAmmoBox) { return false; }

        return TryToNumber(rawValue, out float number) && MathF.Abs(number) < 100f;
    }

    // 一次性用完后销毁物品的状态效果总是写 condition="-100" 之类的极值，对玩家没有信息量；
    // 而持续劣化（每秒扣条件）属于另一类数据，由 Repairable 单独给出，也不在这里重复。
    private static bool ShouldShowProperty(ItemComponent component, StatusEffect effect, string field, object value)
    {
        if (field != "condition") { return true; }
        if (effect.Type != ActionType.OnUse && effect.Type != ActionType.OnSecondaryUse) { return false; }
        if (!effect.TargetTypes.HasFlag(StatusEffect.TargetType.This)) { return false; }

        // 弹药箱扣的是「一发的耐久成本」，玩家要的是能打多少发，那个数字在弹药段里给，这里不重复。
        if (AmmoBox.IsAmmoBox(component?.Item)) { return false; }

        return TryToNumber(value, out float number) && MathF.Abs(number) < 100f;
    }

    // 同一件物品的效果可能来自多个时机（使用、命中、损毁…），分组后加后缀区分；
    // 只有一组时不加，避免每条提示都拖着括号。
    private static string Branch(StatusEffect effect) => effect.Type.ToString().ToLowerInvariant();

    // 带 duration 的效果是按秒持续施加的，写成「-0.32 x 25s」表示速率乘时长，不会被读成总量。
    private static string DurationSuffix(StatusEffect effect)
        => effect.Duration > 0f ? " x " + ValueFormatter.Seconds(effect.Duration) : string.Empty;

    private static string DescribeAffliction(Affliction affliction)
    {
        string text = Localization.Affliction(affliction.Prefab!.Identifier) + " " + ValueFormatter.Signed(affliction.Strength);
        if (affliction.Probability > 0f && affliction.Probability < 0.999f)
        {
            text += ValueFormatter.Note(ValueFormatter.Percent(affliction.Probability));
        }
        return text;
    }

    private static string FormatProperty(string field, object value)
    {
        if (!TryToNumber(value, out float number)) { return string.Empty; }

        return field switch
        {
            "speed" or "health" or "skillreq" => ValueFormatter.Ratio(number),
            "obstructvision" => ValueFormatter.Percent(number),
            "pressure" => ValueFormatter.Meters(number),
            // 这几个字段在游戏里以秒计，不带单位会和倍率类数值混淆。
            "reload" or "closingspeed" => ValueFormatter.Seconds(number),
            _ => ValueFormatter.Signed(number)
        };
    }

    private static bool TryToNumber(object value, out float number)
    {
        switch (value)
        {
            case float f: number = f; return true;
            case double d: number = (float)d; return true;
            case int i: number = i; return true;
            case string s when float.TryParse(s, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out float parsed):
                number = parsed;
                return true;
            default:
                number = 0f;
                return false;
        }
    }

    private static ExplosionEntry ParseExplosion(Explosion explosion)
    {
        Attack attack = explosion.Attack;
        return new ExplosionEntry(attack.Range, AttackInfo.FromAttack(attack), explosion.EmpStrength);
    }

    private static ExplosionEntry ParseExplosionElement(ContentXElement explosionElement)
    {
        float range = explosionElement.GetAttributeFloat("range", 0f);
        AttackInfo attack = AttackInfo.FromElement(explosionElement);
        float empStrength = explosionElement.GetAttributeFloat("empstrength", 0f);
        return new ExplosionEntry(range, attack, empStrength);
    }

    /// <summary>
    /// 按有效爆炸半径聚合输出：过滤纯视觉空爆，同半径合并，不同半径独立成行并按半径升序排列（内圈核心杀伤在前）。
    /// </summary>
    private static void EmitExplosions(InfoSection effects, List<ExplosionEntry> entries)
    {
        if (entries.Count == 0) { return; }

        var byRadius = new Dictionary<string, ExplosionEntry>();
        foreach (ExplosionEntry entry in entries)
        {
            string key = entry.RangePixels > 0f ? ValueFormatter.Meters(entry.RangePixels) : string.Empty;
            if (!byRadius.TryGetValue(key, out ExplosionEntry? merged))
            {
                byRadius[key] = entry;
            }
            else
            {
                merged.Attack.MergeFrom(entry.Attack);
                merged.EmpStrength += entry.EmpStrength;
            }
        }

        string baseLabel = Localization.Field("explosion");
        foreach (KeyValuePair<string, ExplosionEntry> pair in byRadius.OrderBy(p => p.Value.RangePixels))
        {
            ExplosionEntry item = pair.Value;
            var parts = new List<string>();

            string damage = item.Attack.DescribeDamage(buffs: false);
            if (!string.IsNullOrEmpty(damage)) { parts.Add(damage); }
            if (item.Attack.StructureDamage > 0f) { parts.Add(Localization.Field("structuredamage") + " " + ValueFormatter.Number(item.Attack.StructureDamage)); }
            if (item.Attack.ItemDamage > 0f) { parts.Add(Localization.Field("itemdamage") + " " + ValueFormatter.Number(item.Attack.ItemDamage)); }
            if (item.EmpStrength > 0f) { parts.Add("EMP " + ValueFormatter.Number(item.EmpStrength)); }

            if (parts.Count == 0) { continue; }

            string label = string.IsNullOrEmpty(pair.Key)
                ? baseLabel
                : baseLabel + ValueFormatter.Note(pair.Key);
            effects.Add(label, string.Join(ValueFormatter.ListSeparator, parts), LineKind.Negative);
        }
    }

    /// <summary>
    /// 按执行分支（成功/失败等）与效果性质（治疗/增益/副作用/其他属性）分组。
    /// 同一分支同时存在治疗或正负混合时拆分多行，避免红绿混排难以阅读。
    /// </summary>
    private sealed class BranchCollector
    {
        private readonly Dictionary<string, Dictionary<EffectCategory, List<InfoSegment>>> groups
            = new Dictionary<string, Dictionary<EffectCategory, List<InfoSegment>>>();

        public void Add(string branch, EffectCategory category, InfoSegment segment)
        {
            if (string.IsNullOrWhiteSpace(segment.Text)) { return; }
            if (!groups.TryGetValue(branch, out Dictionary<EffectCategory, List<InfoSegment>>? byCategory))
            {
                byCategory = new Dictionary<EffectCategory, List<InfoSegment>>();
                groups[branch] = byCategory;
            }
            if (!byCategory.TryGetValue(category, out List<InfoSegment>? list))
            {
                list = new List<InfoSegment>();
                byCategory[category] = list;
            }
            if (!list.Any(s => s.Text == segment.Text && s.Kind == segment.Kind))
            {
                list.Add(segment);
            }
        }

        public IEnumerable<(string Label, List<InfoSegment> Segments)> Flush()
        {
            if (groups.Count == 0) { yield break; }

            bool multipleBranches = groups.Count > 1;
            EffectCategory[] order = { EffectCategory.Heal, EffectCategory.Buff, EffectCategory.SideEffect, EffectCategory.Other };

            foreach (KeyValuePair<string, Dictionary<EffectCategory, List<InfoSegment>>> pair in groups)
            {
                string branchSuffix = multipleBranches
                    ? ValueFormatter.Note(Localization.Text("action." + pair.Key, pair.Key))
                    : string.Empty;

                Dictionary<EffectCategory, List<InfoSegment>> byCategory = pair.Value;
                bool hasHeal = byCategory.ContainsKey(EffectCategory.Heal);
                bool hasBuff = byCategory.ContainsKey(EffectCategory.Buff);
                bool hasSideEffect = byCategory.ContainsKey(EffectCategory.SideEffect);

                // 有治疗或正负混合时按类别拆行；纯属性类保持简洁的「效果」。
                if (hasHeal || (hasBuff && hasSideEffect) || (hasSideEffect && byCategory.ContainsKey(EffectCategory.Other)))
                {
                    foreach (EffectCategory cat in order)
                    {
                        if (!byCategory.TryGetValue(cat, out List<InfoSegment>? segs) || segs.Count == 0) { continue; }
                        string fieldKey = cat switch
                        {
                            EffectCategory.Heal => "heal",
                            EffectCategory.Buff => "bonus",
                            EffectCategory.SideEffect => "sideeffect",
                            _ => "effect"
                        };
                        yield return (Localization.Field(fieldKey) + branchSuffix, segs);
                    }
                }
                else
                {
                    var combined = new List<InfoSegment>();
                    foreach (EffectCategory cat in order)
                    {
                        if (byCategory.TryGetValue(cat, out List<InfoSegment>? segs))
                        {
                            combined.AddRange(segs);
                        }
                    }
                    if (combined.Count > 0)
                    {
                        yield return (Localization.Field("effect") + branchSuffix, combined);
                    }
                }
            }
        }
    }
}
