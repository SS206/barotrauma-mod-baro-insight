using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Barotrauma;
using static ItemInsight.Data.ValueFormatter;
using Effect = Barotrauma.AfflictionPrefab.Effect;

namespace ItemInsight.Data;

internal static class AfflictionEffectExtractor
{
    private sealed record Stage(Effect Effect, StatTypes[] Stats, InfoSection Triggers);
    private sealed record Period(AfflictionPrefab.PeriodicEffect Effect, InfoSection Triggers);
    private sealed record Profile(Stage[] Stages, Period[] Periods);
    private static readonly Dictionary<AfflictionPrefab, Profile> profiles = new();
    private static readonly FieldInfo? config = typeof(AfflictionPrefab).GetField("configElement",
        BindingFlags.Instance | BindingFlags.NonPublic);
    private static readonly AbilityFlags[] flags = Enum.GetValues<AbilityFlags>();

    public static void Clear() => profiles.Clear();
    internal static string T(string key) => Localization.Text("health." + key.ToLowerInvariant(), key);

    private static Profile Read(AfflictionPrefab prefab)
    {
        var xml = config?.GetValue(prefab) as ContentXElement;
        var effects = xml?.GetChildElements("effect").ToArray();
        var periods = xml?.GetChildElements("periodiceffect").ToArray();
        var stages = prefab.Effects.Select((e, i) => new Stage(e,
            e.AfflictionStatValues.Keys.OrderBy(k => k).ToArray(),
            Triggers(e.StatusEffects, effects?.ElementAtOrDefault(i), null)))
            .OrderBy(s => s.Effect.MinStrength).ToArray();
        return new Profile(stages, prefab.PeriodicEffects.Select((e, i) => new Period(e,
            Triggers(e.StatusEffects, periods?.ElementAtOrDefault(i), e))).ToArray());
    }

    public static ItemDescriptor Build(CharacterHealth health, Affliction a, bool expanded)
    {
        if (!profiles.TryGetValue(a.Prefab, out var profile)) { profiles[a.Prefab] = profile = Read(a.Prefab); }
        var result = new ItemDescriptor();
        var active = a.GetActiveEffect();
        foreach (var stage in profile.Stages)
        {
            Effect e = stage.Effect;
            bool current = e == active;
            if (!expanded && !current) { continue; }
            string heading = expanded ? Range(Number(e.MinStrength), Number(e.MaxStrength))
                + (current ? Note(T("current")) : "") : T("effects");
            var section = new InfoSection(heading, SectionPriority.Effects, SectionGate.Always);
            if (current && a.Strength < a.Prefab.ActivationThreshold)
            {
                section.Add(T("threshold"), Number(a.Prefab.ActivationThreshold));
            }
            else
            {
                Describe(section, health, a, stage, current);
            }
            if (e.StrengthChange != 0)
            {
                section.Add(T("change"), SignedAmount(e.StrengthChange) + "/s",
                    Kind(e.StrengthChange, !a.Prefab.IsBuff));
            }
            section.Lines.AddRange(stage.Triggers.Lines);
            result.Sections.Add(section);
        }
        foreach (var period in profile.Periods)
        {
            var e = period.Effect;
            bool current = a.Strength > e.MinStrength && (e.MaxStrength <= 0 || a.Strength <= e.MaxStrength);
            if (!current && !expanded) { continue; }
            string title = T("periodic") + " " + Range(Number(e.MinStrength),
                Number(e.MaxStrength > 0 ? e.MaxStrength : a.Prefab.MaxStrength));
            var section = result.GetOrAddSection(title + (expanded && current ? Note(T("current")) : ""),
                SectionPriority.Effects, SectionGate.Always);
            section.Lines.AddRange(period.Triggers.Lines);
        }
        return result;
    }

    private static LineKind Kind(float v, bool inverse = false)
        => v == 0 ? LineKind.Neutral : (v > 0) != inverse ? LineKind.Positive : LineKind.Negative;

    private static void Describe(InfoSection section, CharacterHealth health, Affliction a, Stage stage, bool current)
    {
        var e = stage.Effect;
        float factor = current ? e.GetStrengthFactor(a) : 0;
        void Add(string name, float low, float high, float? actual = null, bool percent = true,
            bool inverse = false, bool absolute = false)
        {
            if (low == 0 && high == 0) { return; }
            string Format(float v) => absolute ? Number(v) : percent ? (v > 0 ? "+" : "") + Percent(v) : Signed(v);
            string range = Range(Format(low), Format(high));
            float value = actual ?? (low + (high - low) * factor);
            string now = Format(value);
            if (current && Format(low) != Format(high))
            {
                section.AddSegments(name, new[] { new InfoSegment(now, Kind(value, inverse)),
                    new InfoSegment(Note(range), LineKind.Neutral) }, "");
            }
            else
            {
                section.Add(name, current ? now : range, current ? Kind(value, inverse)
                    : low * high < 0 ? LineKind.Neutral : Kind(low + high, inverse));
            }
        }

        if (!e.ResistanceFor.IsDefaultOrEmpty)
        {
            string targets = JoinList(e.ResistanceFor.Distinct().Select(Localization.Affliction));
            string limbs = JoinList(e.ResistanceLimbs.Select(l => T(l.ToString())));
            Add(T("resistance") + NestSeparator + targets + Note(limbs), e.MinResistance, e.MaxResistance);
        }
        Add(T("speed"), e.MinSpeedMultiplier - 1, e.MaxSpeedMultiplier - 1, current ? a.GetSpeedMultiplier() - 1 : null);
        Add(T("skills"), e.MinSkillMultiplier - 1, e.MaxSkillMultiplier - 1, current ? a.GetSkillMultiplier() - 1 : null);
        foreach (var key in stage.Stats)
        {
            var stat = e.AfflictionStatValues[key];
            string id = key.ToString();
            bool floor = id.EndsWith("SkillOverride", StringComparison.Ordinal);
            bool points = floor || id.EndsWith("SkillBonus", StringComparison.Ordinal)
                || id is "ExtraLevelGain" or "IncreaseFabricationQuality" or "InventoryExtraStackSize"
                    or "MaxAttachableCount" or "ExtraMissionCount" or "ExtraSpecialSalesCount" or "Apprenticeship" or "LockedTalents";
            bool inverse = id is "DebuffDurationMultiplier" or "SoundRangeMultiplier" or "SightRangeMultiplier"
                or "AimWobble" or "HireCostMultiplier" or "ReputationLossMultiplier" or "StoreBuyMultiplier"
                or "StoreBuyMultiplierAffiliated" or "ShipyardBuyMultiplier" or "ShipyardBuyMultiplierAffiliated";
            Add(T(id), stat.MinValue, stat.MaxValue, current ? a.GetStatValue(key) : null, !points, inverse, floor);
        }
        foreach (var flag in flags)
        {
            if (flag != AbilityFlags.None && e.AfflictionAbilityFlags.HasFlag(flag))
            {
                section.Add(T(flag.ToString()), Localization.Text("value.yes"), flag == AbilityFlags.MustWalk
                    ? LineKind.Negative : LineKind.Positive);
            }
        }
        // 原版标题已经显示当前生命值影响。其他阶段不能借用当前档的插值函数。
        if (e.MinVitalityDecrease != 0 || e.MaxVitalityDecrease != 0)
        {
            float scale = e.MultiplyByMaxVitality ? health.MaxVitality : 1;
            float actual = current ? -health.GetVitalityDecreaseWithVitalityMultipliers(a, a.Strength) : 0;
            if (current && e.MaxStrength > e.MinStrength)
            {
                float sample = Math.Max(e.MinStrength, a.Prefab.ActivationThreshold);
                float baseValue = e.MinVitalityDecrease + (e.MaxVitalityDecrease - e.MinVitalityDecrease) * e.GetStrengthFactor(sample);
                if (baseValue == 0) { sample = e.MaxStrength; baseValue = e.MaxVitalityDecrease; }
                if (baseValue != 0) { scale = health.GetVitalityDecreaseWithVitalityMultipliers(a, sample) / baseValue; }
            }
            if (!current || (int)actual == 0 || e.MinVitalityDecrease != e.MaxVitalityDecrease)
            {
                Add(T(current ? "vitality" : "basevitality"), -e.MinVitalityDecrease * scale,
                    -e.MaxVitalityDecrease * scale, actual, false);
            }
        }
        Add(T("blur"), e.MinScreenBlur, e.MaxScreenBlur, current ? a.GetScreenBlurStrength() : null, false, true);
        Add(T("distort"), e.MinScreenDistort, e.MaxScreenDistort, current ? a.GetScreenDistortStrength() : null, false, true);
        Add(T("radial"), e.MinRadialDistort, e.MaxRadialDistort, current ? a.GetRadialDistortStrength() : null, false, true);
        Add(T("grain"), e.MinGrainStrength, e.MaxGrainStrength, current ? a.GetScreenGrainStrength() : null, false, true);
        Add(T("chromatic"), e.MinChromaticAberration, e.MaxChromaticAberration, current ? a.GetChromaticAberrationStrength() : null, false, true);
        Add(T("convulse"), e.ConvulseAmount, e.ConvulseAmount, percent: false, inverse: true);
    }

    private static InfoSection Triggers(IEnumerable<StatusEffect> list, ContentXElement? xml,
        AfflictionPrefab.PeriodicEffect? period)
    {
        var section = new InfoSection("", SectionPriority.Effects, SectionGate.Always);
        var nodes = xml?.GetChildElements("statuseffect").ToArray();
        int index = 0;
        foreach (var effect in list)
        {
            var node = nodes?.ElementAtOrDefault(index++);
            if (node == null) { continue; }
            bool Flag(string key) => node.GetAttributeBool(key, false);
            string action = period != null ? T("every") + " " + Range(Seconds(period.MinInterval), Seconds(period.MaxInterval))
                : T(effect.Type.ToString());
            if (effect.Interval > 0) { action = Join(action, T("interval") + " " + Seconds(effect.Interval)); }
            if (effect.Duration > 0) { action = Join(action, T("duration") + " " + Seconds(effect.Duration)); }
            if (Flag("onlyinside")) { action = Join(action, T("inside")); }
            if (Flag("onlyoutside")) { action = Join(action, T("outside")); }
            if (effect.TargetTypes != StatusEffect.TargetType.Character) { action = Join(action, effect.TargetTypes.ToString()); }
            float delay = node.GetAttributeFloat("delay", 0);
            if (delay > 0) { action = Join(action, T("delay") + " " + Seconds(delay)); }
            var conditions = node.GetChildElements("conditional").SelectMany(c => c.Element.Attributes())
                .Select(x => DescribeCondition(x.Name.LocalName, x.Value));
            string comparison = node.GetAttributeString("conditionalcomparison", node.GetAttributeString("comparison", "Or"));
            string condition = string.Join(" " + T(comparison) + " ", conditions);
            if (condition.Length > 0) { action = Join(action, condition); }
            foreach (var required in node.GetChildElements("requiredaffliction"))
            {
                string id = required.GetAttributeString("type", required.GetAttributeString("identifier", ""));
                action = Join(action, T("requires") + " " + Localization.Affliction(id.ToIdentifier())
                    + " ≥ " + Number(required.GetAttributeFloat("minstrength", 0)));
            }
            foreach (var item in node.GetChildElements("requireditem"))
            {
                action = Join(action, T("requires") + " " + JoinList(item.Element.Attributes().Select(x => x.Value)));
            }
            bool rate = !Flag("disabledeltatime") && !Flag("setvalue")
                && (effect.Duration > 0 || (period == null && effect.Type == ActionType.OnActive && effect.Interval <= 0));
            string unit = rate ? "/s" : "";
            foreach (var added in effect.Afflictions)
            {
                string amount = SignedAmount(added.Strength) + unit;
                if (added.Probability < 1) { amount += Note(Percent(added.Probability)); }
                if (Flag("multiplyafflictionsbymaxvitality")) { amount += Note(T("scaled")); }
                section.Add(action, Localization.Affliction(added.Identifier) + " " + amount,
                    Kind(added.Strength, !added.Prefab.IsBuff));
            }
            foreach (var (id, amount) in effect.ReduceAffliction)
            {
                bool buff = AfflictionPrefab.Prefabs.TryGet(id, out var p) && p.IsBuff;
                string change = SignedAmount(-amount) + unit;
                section.Add(action, Localization.Affliction(id) + " " + change, Kind(amount, buff));
            }
            foreach (var (property, value) in effect.PropertyEffects)
            {
                string field = property.Value.ToLowerInvariant();
                // PropertyEffects 也可能含触发器元数据，仅列出可确认的角色属性。
                if (field is not ("pressureprotection" or "speedmultiplier" or "healthmultiplier"
                    or "usehulloxygen" or "oxygen" or "oxygenavailable" or "lowpassmultiplier"
                    or "obstructvision" or "indetectable")) { continue; }
                string text = Value(value);
                var kind = LineKind.Neutral;
                if (value is float or int)
                {
                    float v = Convert.ToSingle(value);
                    if (field is "speedmultiplier" or "healthmultiplier" && Flag("setvalue"))
                    {
                        text = Ratio(v);
                        kind = Kind(v - 1);
                    }
                    else
                    {
                        text += (field == "pressureprotection" ? "m" : "") + unit;
                        if (field == "pressureprotection") { kind = Kind(v); }
                    }
                }
                section.Add(action + NestSeparator + T(field), text, kind);
            }
        }
        return section;
    }

    private static string DescribeCondition(string key, string value)
    {
        string name = Localization.Optional("health." + key.ToLowerInvariant()) ?? Localization.Affliction(key.ToIdentifier());
        if (bool.TryParse(value, out bool yes)) { return name + " = " + Value(yes); }
        string[] parts = value.Split(' ', 2);
        string op = parts[0].ToLowerInvariant() switch
        {
            "gt" => ">", "gte" => "≥", "lt" => "<", "lte" => "≤", "neq" => "≠", "eq" => "=", _ => ""
        };
        return name + " " + (op.Length > 0 && parts.Length == 2 ? op + " " + parts[1] : "= " + value);
    }
}
