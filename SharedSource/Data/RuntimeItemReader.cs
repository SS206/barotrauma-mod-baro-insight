using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Barotrauma;
using Barotrauma.Items.Components;
using static BaroInsight.Data.ValueFormatter;

namespace BaroInsight.Data;

/// <summary>预览只依赖物品。角色条件固定为站立、可以跑动、无交互。</summary>
internal sealed class RuntimeItemContext
{
    private static readonly Lazy<Func<ItemContainer, Item, RelatedItem?>?> findRule = new(() =>
        typeof(ItemContainer).GetMethod("FindContainableItem", BindingFlags.NonPublic | BindingFlags.Public |
            BindingFlags.Instance, null, new[] { typeof(Item) }, null)?
            .CreateDelegate<Func<ItemContainer, Item, RelatedItem?>>());
    private static readonly FieldInfo? setValue = typeof(StatusEffect).GetField("setValue",
        BindingFlags.Instance | BindingFlags.NonPublic);

    public readonly Item Item;
    public readonly List<Item> ActiveChildren = new();
    private readonly List<(Item Source, Identifier Field, float Value)> assignments = new();

    public RuntimeItemContext(Item item) => Item = item;

    public void ReadSlots()
    {
        foreach (var container in Item.GetComponents<ItemContainer>())
        {
            foreach (var child in container.Inventory.AllItems)
            {
                if (child == null || child.Removed) { continue; }
                var lookup = findRule.Value;
                var match = lookup != null ? lookup(container, child)
                    : container.ContainableItems?.Find(r => r.MatchesItem(child))
                        ?? container.AllSubContainableItems?.Find(r => r.MatchesItem(child));
                if (match == null) { continue; }
                if (match.SetActive) { ActiveChildren.Add(child); }
                if (match.StatusEffects == null) { continue; }
                foreach (var effect in match.StatusEffects)
                {
                    // 容器直接写入的属性已包含在实例值中。仅记录来源，不再次应用。
                    if (effect.Type is not (ActionType.OnContaining or ActionType.OnInserted) ||
                        !effect.HasTargetType(StatusEffect.TargetType.This) || setValue?.GetValue(effect) is not true) { continue; }
                    foreach (var (field, value) in effect.PropertyEffects)
                    {
                        if (value is float or int) { assignments.Add((child, field, Convert.ToSingle(value))); }
                    }
                }
            }
        }
    }

    public string? Source(string field, float actual)
    {
        Item? source = null;
        foreach (var assignment in assignments)
        {
            if (assignment.Field != field || MathF.Abs(assignment.Value - actual) > 0.00001f) { continue; }
            if (source != null && source != assignment.Source) { return null; }
            source = assignment.Source;
        }
        return source == null ? null : Localization.Item(source.Prefab.Identifier);
    }
}

internal interface IRuntimeStatProvider
{
    void Collect(RuntimeItemContext context, RuntimeModifiers modifiers);
    void Clear();
}

internal sealed class RuntimeModifiers
{
    public float Speed, Damage, SpreadReduction;
    public float SpreadScale = 1f;
    public readonly InfoSection Sources = new(Localization.Text("runtime.sources"), SectionPriority.Effects, SectionGate.ShiftHeld);
    public readonly InfoSection Extra = new(Localization.Text("runtime.extra"), SectionPriority.Effects, SectionGate.ShiftHeld);
    public readonly InfoSection Conditions = new(Localization.Text("runtime.conditions"), SectionPriority.Effects, SectionGate.ShiftHeld);
}

/// <summary>只保存动态行。刷新比较与描述生成共用同一组已格式化的值，包括 Shift 来源与配色。</summary>
internal sealed class RuntimeItemSnapshot
{
    public readonly List<InfoSection> Sections = new();
    public bool ShowAcceptedAmmo;

    public bool Matches(RuntimeItemSnapshot? other)
    {
        if (other == null || other.ShowAcceptedAmmo != ShowAcceptedAmmo || Sections.Count != other.Sections.Count)
        {
            return false;
        }
        for (int i = 0; i < Sections.Count; i++)
        {
            var left = Sections[i];
            var right = other.Sections[i];
            if (left.Title != right.Title || left.Gate != right.Gate || left.Priority != right.Priority ||
                left.Lines.Count != right.Lines.Count) { return false; }
            for (int j = 0; j < left.Lines.Count; j++)
            {
                var a = left.Lines[j];
                var b = right.Lines[j];
                if (a.Label != b.Label || a.Separator != b.Separator || !a.Segments.SequenceEqual(b.Segments)) { return false; }
            }
        }
        return true;
    }

    public void Append(ItemPrefab prefab, ItemDescriptor descriptor)
    {
        foreach (var section in Sections)
        {
            if (section.IsEmpty) { continue; }
            descriptor.GetOrAddSection(section.Title, section.Priority, section.Gate).Lines.AddRange(section.Lines);
        }
        if (ShowAcceptedAmmo) { ComponentExtractor.ExtractAcceptedAmmo(prefab, descriptor); }
    }
}

internal static class RuntimeItemReader
{
    private static readonly IRuntimeStatProvider provider = new TsmAttachmentProvider();
    private static readonly Dictionary<ItemPrefab, Values[]> defaults = new();
    private static bool reported;

    public static void Clear()
    {
        defaults.Clear();
        provider.Clear();
        reported = false;
    }

    // 配置缺省值与游戏组件 Serialize 的默认值一致。实例覆盖始终相对原型计算。
    internal readonly record struct Values(float Spread, float Unskilled, float Interval, float LowSkillInterval,
        float Skill, float Count, float Damage, float Penetration, float Impulse, float Charge,
        float DualInterval, float DualSpread)
    {
        public static Values FromXml(ContentXElement xml) => new(
            xml.GetAttributeFloat("spread", 0), xml.GetAttributeFloat("unskilledspread", 0),
            xml.GetAttributeFloat("reload", 1), xml.GetAttributeFloat("reloadnoskill", 1),
            xml.GetAttributeFloat("reloadskillrequirement", 0), xml.GetAttributeInt("projectilecount", 1),
            xml.GetAttributeFloat("weapondamagemodifier", 1), xml.GetAttributeFloat("penetration", 0),
            xml.GetAttributeFloat("launchimpulse", 0), xml.GetAttributeFloat("maxchargetime", 0),
            xml.GetAttributeFloat("dualwieldreloadtimepenaltymultiplier", 1),
            xml.GetAttributeFloat("dualwieldaccuracypenalty", 0));

        public static Values Read(RangedWeapon w) => new(w.Spread, w.UnskilledSpread, w.Reload, w.ReloadNoSkill,
            w.ReloadSkillRequirement, w.ProjectileCount, w.WeaponDamageModifier, w.Penetration, w.LaunchImpulse,
            w.MaxChargeTime, w.DualWieldReloadTimePenaltyMultiplier, w.DualWieldAccuracyPenalty);

        public float MeanSpread => (Spread + Math.Max(Spread, Unskilled)) * 0.5f;
    }

    public static RuntimeItemSnapshot? Capture(Item item)
    {
        if (item.GetComponent<RangedWeapon>() == null) { return null; }

        if (!defaults.TryGetValue(item.Prefab, out var config))
        {
            config = DescriptorBuilder.ResolveConfigElement(item.Prefab)?.GetChildElements("RangedWeapon")
                .Select(Values.FromXml).ToArray() ?? Array.Empty<Values>();
            defaults[item.Prefab] = config;
        }

        var snapshot = new RuntimeItemSnapshot();
        var modifiers = new RuntimeModifiers();
        var context = new RuntimeItemContext(item);
        try
        {
            context.ReadSlots();
            provider.Collect(context, modifiers);
        }
        catch (Exception ex)
        {
            // 即使兼容层在采集途中失败，也不能留下部分叠加的修正。
            modifiers = new RuntimeModifiers();
            if (!reported) { reported = true; Commands.ReportError(ex); }
        }

        float qualitySpeed = item.GetQualityModifier(Quality.StatType.FiringRateMultiplier);
        float qualityDamage = item.GetQualityModifier(Quality.StatType.FirepowerMultiplier);
        var quality = new List<string>();
        if (qualitySpeed != 0) { quality.Add(AfflictionEffectExtractor.T("RangedAttackSpeed") + " " + SignedPercent(qualitySpeed)); }
        if (qualityDamage != 0) { quality.Add(Localization.Field("damagemodifier") + " " + SignedPercent(qualityDamage)); }
        modifiers.Sources.AddIfNotEmpty(Localization.Text("runtime.quality"), JoinList(quality));

        int index = 0;
        bool multiple = item.GetComponents<RangedWeapon>().Skip(1).Any();
        foreach (var component in item.GetComponents<RangedWeapon>())
        {
            var instance = Values.Read(component);
            Values? baseline = index < config.Length ? config[index] : null;
            index++;
            var ammo = ProjectileResolver.Loaded(component, out bool predicted);
            string suffix = multiple ? " #" + index : "";
            var current = new InfoSection(Localization.Text("runtime.current") + suffix, SectionPriority.Effects, SectionGate.Always);
            var basic = new InfoSection(Localization.Section("basic") + suffix, SectionPriority.Basic, SectionGate.Always);
            Describe(context, instance, baseline, ammo, modifiers, qualitySpeed, qualityDamage, current, basic, suffix);
            snapshot.Sections.Add(current);
            snapshot.Sections.Add(basic);
            if (ammo == null) { snapshot.ShowAcceptedAmmo = true; }
            else
            {
                var loaded = new InfoSection(Localization.Section("ammo") + suffix, SectionPriority.Basic, SectionGate.Always);
                loaded.Add(predicted ? Localization.Text("runtime.configuration") : Localization.Field("loadedammo"),
                    Localization.Item(ammo.Prefab.Identifier));
                loaded.AddIfNotEmpty(Localization.Field("projectile"),
                    string.Join(" | ", ComponentExtractor.SummarizeDamage(ammo)), LineKind.Negative);
                snapshot.Sections.Add(loaded);
            }
        }
        snapshot.Sections.Add(modifiers.Sources);
        snapshot.Sections.Add(modifiers.Extra);
        snapshot.Sections.Add(modifiers.Conditions);
        return snapshot;
    }

    internal static string SignedPercent(float value) => (value > 0 ? "+" : "") + Percent(value);

    private static void Describe(RuntimeItemContext context, Values instance, Values? baseline, ProjectileResolver.Resolved? ammo,
        RuntimeModifiers modifiers, float qualitySpeed, float qualityDamage, InfoSection current, InfoSection basic, string suffix)
    {
        Values standard = baseline ?? instance;
        var overrides = new List<string>();
        void Compare(InfoSection section, string key, float raw, float original, float value,
            Func<float, string> format, bool smallerBetter = false, float neutral = 0)
        {
            if (!float.IsFinite(value) || !float.IsFinite(raw)) { return; }
            string label = Localization.Field(key);
            string now = format(value);
            string reference = format(original);
            if (baseline.HasValue && format(raw) != reference)
            {
                string field = key switch
                {
                    "interval" => "reload", "intervalnoskill" => "reloadnoskill", "projectiles" => "projectilecount",
                    "damagemodifier" => "weapondamagemodifier", "recoil" => "launchimpulse", "chargetime" => "maxchargetime",
                    "reloadskill" => "reloadskillrequirement", "dualwieldreload" => "dualwieldreloadtimepenaltymultiplier",
                    "dualwieldspread" => "dualwieldaccuracypenalty", _ => key
                };
                string? source = context.Source(field, raw);
                string change = label + " " + format(raw);
                if (source != null) { modifiers.Sources.Add(source + suffix, change); }
                else { overrides.Add(change); }
            }
            if (now == format(neutral) && raw == neutral && (!baseline.HasValue || now == reference)) { return; }
            AddComparison(section, label, value, baseline.HasValue ? original : value, format, smallerBetter);
        }

        float speed = Math.Max(0.05f, 1 + modifiers.Speed) * Math.Max(0.05f, 1 + qualitySpeed);
        float damage = instance.Damage * (1 + qualityDamage) * Math.Max(0, 1 + modifiers.Damage);
        float spread = instance.MeanSpread * modifiers.SpreadScale / Math.Max(0.05f, 1 + modifiers.SpreadReduction);
        Compare(current, "recoil", instance.Impulse, standard.Impulse, instance.Impulse + (ammo?.LaunchImpulse ?? 0), Number, true);
        Compare(current, "spread", instance.MeanSpread, standard.MeanSpread, spread, Degrees, true);
        if (ammo != null)
        {
            var element = DescriptorBuilder.ResolveConfigElement(ammo.Prefab)?.GetChildElement("Projectile");
            float baseSpread = element?.GetAttributeFloat("spread", 0) ?? ammo.Spread;
            if (ammo.Spread > 0 || baseSpread > 0)
            {
                AddComparison(current, Localization.Section("ammo") + NestSeparator + Localization.Field("spread"),
                    ammo.Spread * modifiers.SpreadScale, baseSpread, Degrees, smallerBetter: true);
            }
            if (ammo.HitScanMaxRange > 0)
            {
                AddComparison(current, Localization.Field("firerange"), ammo.HitScanMaxRange,
                    element?.GetAttributeFloat("hitscanmaxrange", ammo.HitScanMaxRange) ?? ammo.HitScanMaxRange, Meters);
            }
            else if (ammo.DeactivationTime > 0)
            {
                AddComparison(current, Localization.Field("lifetime"), ammo.DeactivationTime,
                    element?.GetAttributeFloat("deactivationtime", ammo.DeactivationTime) ?? ammo.DeactivationTime, Seconds);
            }
            if (ammo.LaunchImpulse != 0)
            {
                modifiers.Sources.Add(Localization.Item(ammo.Prefab.Identifier) + suffix,
                    Localization.Field("recoil") + " " + Signed(ammo.LaunchImpulse));
            }
        }
        Compare(current, "interval", instance.Interval, standard.Interval, instance.Interval / speed, Seconds, true);
        Compare(current, "damagemodifier", instance.Damage, standard.Damage, damage, Ratio, neutral: 1);
        Compare(current, "penetration", instance.Penetration, standard.Penetration, instance.Penetration, Percent);
        Compare(current, "projectiles", instance.Count, standard.Count, instance.Count, Number, neutral: 1);
        if (instance.Skill > 0 || standard.Skill > 0 || instance.LowSkillInterval != standard.LowSkillInterval)
        {
            Compare(basic, "intervalnoskill", instance.LowSkillInterval, standard.LowSkillInterval,
                instance.LowSkillInterval / speed, Seconds, true);
        }
        Compare(basic, "reloadskill", instance.Skill, standard.Skill, instance.Skill, Number, true);
        Compare(basic, "chargetime", instance.Charge, standard.Charge, instance.Charge, Seconds, true);
        Compare(basic, "dualwieldreload", instance.DualInterval, standard.DualInterval, instance.DualInterval, Ratio, true, 1);
        Compare(basic, "dualwieldspread", instance.DualSpread, standard.DualSpread, instance.DualSpread, Degrees, true);
        modifiers.Sources.AddIfNotEmpty(Localization.Text("runtime.instance") + suffix, JoinList(overrides));
    }

    private static void AddComparison(InfoSection section, string label, float value, float original,
        Func<float, string> format, bool smallerBetter = false)
    {
        string now = format(value);
        string reference = format(original);
        if (now == reference) { section.Add(label, now); return; }
        var kind = (value < original) == smallerBetter ? LineKind.Positive : LineKind.Negative;
        section.AddSegments(label, new[] { new InfoSegment(now, kind),
            new InfoSegment(Note(Localization.Text("runtime.base") + " " + reference), LineKind.Neutral) }, "");
    }
}
