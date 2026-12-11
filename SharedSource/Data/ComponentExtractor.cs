using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Barotrauma;
using Barotrauma.Items.Components;

namespace ItemInsight.Data;

/// <summary>
/// 按组件类型输出玩家实际会用来做判断的数值。不认识的技术字段一律不在此处输出，交给模组信息段落。
/// </summary>
internal static class ComponentExtractor
{
    /// <summary>
    /// 没有组件实例时（商店、制作台列表只有 ItemPrefab），直接从原型 XML 提取静态可确定的组件属性。
    /// </summary>
    public static void ExtractFromElement(ItemPrefab prefab, ContentXElement config, ItemDescriptor descriptor, bool includeWearableDefense = false)
    {
        InfoSection basic = descriptor.GetOrAddSection(
            Localization.Section("basic"), SectionPriority.Basic, SectionGate.Always);

        bool hasWeapon = false;
        bool hasProjectileData = false;
        bool wearableDefenseExtracted = false;
        var containers = new List<ContentXElement>();

        foreach (ContentXElement element in config.Elements())
        {
            string name = element.Name.LocalName;
            if (string.Equals(name, "Turret", StringComparison.OrdinalIgnoreCase))
            {
                hasWeapon = true;
                ExtractTurretElement(prefab, element, descriptor, basic);
            }
            else if (string.Equals(name, "RangedWeapon", StringComparison.OrdinalIgnoreCase))
            {
                hasWeapon = true;
                ExtractRangedWeaponElement(prefab, element, descriptor, basic);
            }
            else if (string.Equals(name, "Projectile", StringComparison.OrdinalIgnoreCase))
            {
                if (ExtractProjectileElement(prefab, element, descriptor, basic))
                {
                    hasProjectileData = true;
                }
            }
            else if (string.Equals(name, "ItemContainer", StringComparison.OrdinalIgnoreCase))
            {
                containers.Add(element);
            }
            else if (string.Equals(name, "PowerContainer", StringComparison.OrdinalIgnoreCase))
            {
                ExtractPowerContainerElement(element, basic);
            }
            else if (string.Equals(name, "Wearable", StringComparison.OrdinalIgnoreCase))
            {
                ExtractWearableElement(element, basic, ref wearableDefenseExtracted, includeWearableDefense);
            }
            else if (string.Equals(name, "LightComponent", StringComparison.OrdinalIgnoreCase))
            {
                ExtractLightElement(element, basic);
            }
            else if (string.Equals(name, "Engine", StringComparison.OrdinalIgnoreCase))
            {
                ExtractEngineElement(element, basic);
            }
            else if (string.Equals(name, "Pump", StringComparison.OrdinalIgnoreCase))
            {
                ExtractPumpElement(element, basic);
            }
            else if (string.Equals(name, "Repairable", StringComparison.OrdinalIgnoreCase))
            {
                ExtractRepairableElement(element, basic);
            }
            else if (string.Equals(name, "MeleeWeapon", StringComparison.OrdinalIgnoreCase))
            {
                ExtractMelee(element, descriptor, basic);
            }
            else if (string.Equals(name, "Throwable", StringComparison.OrdinalIgnoreCase))
            {
                ExtractThrowable(element, basic);
            }
            else if (string.Equals(name, "Powered", StringComparison.OrdinalIgnoreCase))
            {
                float powerConsumption = element.GetAttributeFloat("powerconsumption", 0f);
                if (powerConsumption > 0f)
                {
                    basic.Add(Localization.Field("powerusage"), ValueFormatter.Number(powerConsumption) + "/s");
                }
            }
        }

        if (!hasWeapon && !hasProjectileData)
        {
            foreach (ContentXElement container in containers)
            {
                ExtractContainerElement(prefab, container, descriptor);
            }
        }
    }

    public static void Extract(ItemComponent component, ItemDescriptor descriptor)
    {
        InfoSection basic = descriptor.GetOrAddSection(
            Localization.Section("basic"), SectionPriority.Basic, SectionGate.Always);

        switch (component)
        {
            case Turret turret: ExtractTurret(turret, descriptor, basic); return;
            case RangedWeapon ranged: ExtractRangedWeapon(ranged, descriptor, basic); return;
            case Projectile projectile: ExtractProjectile(projectile, descriptor, basic); return;
            case ItemContainer container: ExtractContainer(container, descriptor); return;
            case PowerContainer power: ExtractPowerContainer(power, basic); return;
            case Wearable wearable: ExtractWearable(wearable, basic); return;
            case LightComponent light: ExtractLight(light, basic); return;
            case Engine engine: ExtractEngine(engine, basic); return;
            case Pump pump: ExtractPump(pump, basic); return;
            case Repairable repairable: ExtractRepairable(repairable, basic); return;
        }

        // 近战、投掷物、电击器的组件类型是 internal，拿不到强类型引用，只能读组件自己的 XML 元素。
        ContentXElement? element = component.originalElement;
        if (element == null) { return; }

        if (string.Equals(component.Name, "MeleeWeapon", StringComparison.OrdinalIgnoreCase))
        {
            ExtractMelee(element, descriptor, basic);
        }
        else if (string.Equals(component.Name, "Throwable", StringComparison.OrdinalIgnoreCase))
        {
            ExtractThrowable(element, basic);
        }
    }

    private static void ExtractTurretElement(ItemPrefab prefab, ContentXElement element, ItemDescriptor descriptor, InfoSection section)
    {
        float reload = element.GetAttributeFloat("reload", 0f);
        int projectileCount = element.GetAttributeInt("projectilecount", 1);
        int shotsPerBurst = element.GetAttributeInt("shotsperburst", 1);
        float spread = element.GetAttributeFloat("spread", 0f);
        float damageMultiplier = element.GetAttributeFloat("damagemultiplier", 1f);

        var summary = new List<string>();
        if (reload > 0f) { summary.Add(Localization.Field("interval") + " " + ValueFormatter.Seconds(reload)); }
        if (projectileCount > 1) { summary.Add(Localization.Field("projectiles") + " " + ValueFormatter.Number(projectileCount)); }
        if (shotsPerBurst > 1) { summary.Add(Localization.Field("shotsperburst") + " " + ValueFormatter.Number(shotsPerBurst)); }
        if (spread > 0f) { summary.Add(Localization.Field("spread") + " " + ValueFormatter.Degrees(spread)); }
        if (!NearlyOne(damageMultiplier)) { summary.Add(Localization.Field("damagemodifier") + " " + ValueFormatter.Ratio(damageMultiplier)); }

        if (summary.Count > 0)
        {
            InfoSection effects = descriptor.GetOrAddSection(
                Localization.Section("effects"), SectionPriority.Effects, SectionGate.Always);
            effects.Add(Localization.Field("weapon"), string.Join(" | ", summary));
        }

        float delayBetweenBursts = element.GetAttributeFloat("delaybetweenbursts", 0f);
        float maxChargeTime = element.GetAttributeFloat("maxchargetime", 0f);
        float aiRange = element.GetAttributeFloat("airange", 0f);
        float maxAngleOffset = element.GetAttributeFloat("maxangleoffset", 0f);
        float turnSpeed = element.GetAttributeFloat("rotationspeedhighskill", 0f);

        if (delayBetweenBursts > 0f) { section.Add(Localization.Field("burstdelay"), ValueFormatter.Seconds(delayBetweenBursts)); }
        if (maxChargeTime > 0f) { section.Add(Localization.Field("chargetime"), ValueFormatter.Seconds(maxChargeTime)); }
        if (aiRange > 0f) { section.Add(Localization.Field("airange"), ValueFormatter.Meters(aiRange)); }
        if (maxAngleOffset > 0f) { section.Add(Localization.Field("aimtolerance"), ValueFormatter.Degrees(maxAngleOffset)); }
        if (turnSpeed > 0f) { section.Add(Localization.Field("turnspeed"), ValueFormatter.Number(turnSpeed) + " rad/s"); }

        ExtractAcceptedAmmo(prefab, descriptor);
    }

    private static void ExtractRangedWeaponElement(ItemPrefab prefab, ContentXElement element, ItemDescriptor descriptor, InfoSection section)
    {
        InfoSection effects = descriptor.GetOrAddSection(
            Localization.Section("effects"), SectionPriority.Effects, SectionGate.Always);

        float launchImpulse = element.GetAttributeFloat("launchimpulse", 0f);
        ProjectileResolver.Resolved? resolved = ProjectileResolver.For(prefab);
        float totalImpulse = launchImpulse + (resolved?.LaunchImpulse ?? 0f);
        if (totalImpulse > 0f)
        {
            effects.AddIfNotEmpty(Localization.Field("recoil"), ValueFormatter.Number(totalImpulse), LineKind.Positive);
        }

        float spread = element.GetAttributeFloat("spread", 0f);
        float unskilledSpread = element.GetAttributeFloat("unskilledspread", spread);
        effects.AddIfNotEmpty(Localization.Field("spread"),
            FormatWeaponSpread(spread, unskilledSpread, resolved),
            LineKind.Positive);

        if (resolved != null)
        {
            string range = resolved.HitScanMaxRange > 0f
                ? ValueFormatter.Meters(resolved.HitScanMaxRange)
                : resolved.DeactivationTime > 0f
                    ? ValueFormatter.Seconds(resolved.DeactivationTime)
                    : string.Empty;
            effects.AddIfNotEmpty(Localization.Field("firerange"), range, LineKind.Positive);
        }

        float reload = element.GetAttributeFloat("reload", 0f);
        int projectileCount = element.GetAttributeInt("projectilecount", 1);
        float weaponDamageModifier = element.GetAttributeFloat("weapondamagemodifier", 1f);
        float penetration = element.GetAttributeFloat("penetration", 0f);

        var summary = new List<string>();
        if (reload > 0f) { summary.Add(Localization.Field("interval") + " " + ValueFormatter.Seconds(reload)); }
        if (projectileCount > 1) { summary.Add(Localization.Field("projectiles") + " " + ValueFormatter.Number(projectileCount)); }
        if (!NearlyOne(weaponDamageModifier)) { summary.Add(Localization.Field("damagemodifier") + " " + ValueFormatter.Ratio(weaponDamageModifier)); }
        if (penetration > 0f) { summary.Add(Localization.Field("penetration") + " " + ValueFormatter.Percent(penetration)); }

        if (summary.Count > 0)
        {
            effects.Add(Localization.Field("weapon"), string.Join(" | ", summary));
        }

        float reloadNoSkill = element.GetAttributeFloat("reloadnoskill", 0f);
        float reloadSkillReq = element.GetAttributeFloat("reloadskillrequirement", 0f);
        float maxChargeTime = element.GetAttributeFloat("maxchargetime", 0f);
        float dualReload = element.GetAttributeFloat("dualwieldreloadtimepenaltymultiplier", 1f);
        float dualSpread = element.GetAttributeFloat("dualwieldaccuracypenalty", 0f);

        if (reloadNoSkill > 0f && !NearlyEqual(reloadNoSkill, reload))
        {
            section.Add(Localization.Field("intervalnoskill"), ValueFormatter.Seconds(reloadNoSkill));
        }
        if (reloadSkillReq > 0f) { section.Add(Localization.Field("reloadskill"), ValueFormatter.Number(reloadSkillReq)); }
        if (maxChargeTime > 0f) { section.Add(Localization.Field("chargetime"), ValueFormatter.Seconds(maxChargeTime)); }
        if (!NearlyOne(dualReload)) { section.Add(Localization.Field("dualwieldreload"), ValueFormatter.Ratio(dualReload)); }
        if (dualSpread > 0f) { section.Add(Localization.Field("dualwieldspread"), ValueFormatter.Degrees(dualSpread)); }

        ExtractAcceptedAmmo(prefab, descriptor);
    }

    private static bool ExtractProjectileElement(ItemPrefab prefab, ContentXElement element, ItemDescriptor descriptor, InfoSection section)
    {
        ContentXElement? attackElement = element.GetChildElement("Attack");
        AttackInfo attack = AttackInfo.FromElement(attackElement);
        if (!attack.HasDamage)
        {
            attack.AppendFromProjectileEffects(element);
        }
        int hitScanCount = element.GetAttributeInt("hitscancount", 1);

        var summary = new List<string>();
        string damage = attack.DescribeDamage(buffs: false);
        if (!string.IsNullOrEmpty(damage)) { summary.Add(damage); }
        if (attack.Penetration > 0f) { summary.Add(Localization.Field("penetration") + " " + ValueFormatter.Percent(attack.Penetration)); }
        if (hitScanCount > 1) { summary.Add(Localization.Field("hits") + " " + ValueFormatter.Number(hitScanCount)); }

        bool emitted = false;
        if (summary.Count == 0)
        {
            // 载体弹丸/霰弹壳自身无 Attack，回退到 SpawnItem / 容器解析子弹丸伤害。
            ProjectileResolver.Resolved? resolved = ProjectileResolver.For(prefab);
            summary = SummarizeDamage(resolved);
            int shots = AmmoBox.ShotCount(prefab);
            if (shots > 1) { summary.Add(Localization.Field("ammocount") + " " + ValueFormatter.Number(shots)); }
        }

        if (summary.Count > 0)
        {
            InfoSection effects = descriptor.GetOrAddSection(
                Localization.Section("effects"), SectionPriority.Effects, SectionGate.Always);
            effects.Add(Localization.Field("projectile"), string.Join(" | ", summary), LineKind.Negative);
            emitted = true;
        }

        if (attack.StructureDamage > 0f) { section.Add(Localization.Field("structuredamage"), ValueFormatter.Number(attack.StructureDamage)); }
        if (attack.ItemDamage > 0f) { section.Add(Localization.Field("itemdamage"), ValueFormatter.Number(attack.ItemDamage)); }
        if (attack.Force > 0f) { section.Add(Localization.Field("force"), ValueFormatter.Number(attack.Force)); }
        if (attack.SeverLimbsProbability > 0f) { section.Add(Localization.Field("severchance"), ValueFormatter.Percent(attack.SeverLimbsProbability)); }

        float spread = element.GetAttributeFloat("spread", 0f);
        int maxTargets = element.GetAttributeInt("maxtargetstohit", 1);
        int maxWalls = element.GetAttributeInt("maxstructurestohit", 0);
        float lifetime = element.GetAttributeFloat("deactivationtime", 0f);
        bool doesStick = element.GetAttributeBool("doesstick", false);
        float stickDuration = element.GetAttributeFloat("stickduration", 0f);

        if (spread > 0f) { section.Add(Localization.Field("spread"), ValueFormatter.Degrees(spread)); }
        if (maxTargets > 1) { section.Add(Localization.Field("maxtargets"), ValueFormatter.Number(maxTargets)); }
        if (maxWalls > 0) { section.Add(Localization.Field("maxwalls"), ValueFormatter.Number(maxWalls)); }
        if (lifetime > 0f) { section.Add(Localization.Field("lifetime"), ValueFormatter.Seconds(lifetime)); }
        if (doesStick)
        {
            section.Add(Localization.Field("sticks"),
                stickDuration > 0f ? ValueFormatter.Seconds(stickDuration) : Localization.Text("value.yes", "yes"));
        }
        return emitted;
    }

    private static void ExtractContainerElement(ItemPrefab prefab, ContentXElement element, ItemDescriptor descriptor)
    {
        int shots = AmmoBox.ShotCount(prefab);
        ProjectileResolver.Resolved? resolved = ProjectileResolver.For(prefab);
        int capacity = element.GetAttributeInt("capacity", 5);
        int pelletCount = CountSpawnedProjectiles(element, resolved);
        bool isClosedAmmoContainer = IsClosedAmmoContainer(element, pelletCount);

        if (shots <= 1 && (resolved == null || (capacity > 2 && !isClosedAmmoContainer))) { return; }

        List<string> summary = SummarizeDamage(resolved);
        if (shots <= 1 && pelletCount > 1 && (resolved?.PelletCount ?? 1) <= 1)
        {
            summary.Add(Localization.Field("projectiles") + " " + ValueFormatter.Number(pelletCount));
        }
        if (shots > 1) { summary.Add(Localization.Field("ammocount") + " " + ValueFormatter.Number(shots)); }
        if (summary.Count == 0) { return; }

        InfoSection effects = descriptor.GetOrAddSection(
            Localization.Section("effects"), SectionPriority.Effects, SectionGate.Always);
        effects.Add(Localization.Field("projectile"), string.Join(" | ", summary), LineKind.Negative);
    }

    private static void ExtractPowerContainerElement(ContentXElement element, InfoSection section)
    {
        float capacity = element.GetAttributeFloat("capacity", 0f);
        float maxOutput = element.GetAttributeFloat("maxoutput", 0f);
        if (capacity > 0f) { section.Add(Localization.Field("batterycapacity"), ValueFormatter.Number(capacity)); }
        if (maxOutput > 0f) { section.Add(Localization.Field("maxoutput"), ValueFormatter.Number(maxOutput)); }
    }

    private static void ExtractWearableElement(ContentXElement element, InfoSection section, ref bool defenseExtracted, bool includeWearableDefense)
    {
        // 制作台列表不显示原版防御属性，需要从原型 XML 补齐；商店界面不重复显示防御数值。
        if (includeWearableDefense && !defenseExtracted && ExtractWearableDefense(element, section))
        {
            defenseExtracted = true;
        }
        ExtractWearableCoverage(element, section);

        float pressure = element.GetAttributeFloat("pressureprotection", 0f);
        if (pressure <= 0f)
        {
            foreach (ContentXElement effect in element.GetChildElements("StatusEffect"))
            {
                float effectPressure = effect.GetAttributeFloat("pressureprotection", 0f);
                if (effectPressure > pressure) { pressure = effectPressure; }
            }
        }
        if (pressure > 0f)
        {
            section.Add(Localization.Field("pressureprotection"), ValueFormatter.Number(pressure) + "m", LineKind.Negative);
        }

        var skills = new List<string>();
        foreach (ContentXElement modifier in element.GetChildElements("SkillModifier"))
        {
            Identifier skillId = modifier.GetAttributeIdentifier("skillidentifier", Identifier.Empty);
            float skillValue = modifier.GetAttributeFloat("skillvalue", 0f);
            if (!skillId.IsEmpty && MathF.Abs(skillValue) > 0.0001f)
            {
                skills.Add(Localization.Skill(skillId) + " " + ValueFormatter.Signed(skillValue));
            }
        }
        if (skills.Count > 0)
        {
            section.AddIfNotEmpty(Localization.Field("skillbonus"), string.Join(ValueFormatter.ListSeparator, skills), LineKind.Positive);
        }
    }

    private static bool ExtractWearableDefense(ContentXElement element, InfoSection section)
    {
        var segments = new List<InfoSegment>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (ContentXElement modifier in element.GetChildElements("damagemodifier"))
        {
            float dmgMult = modifier.GetAttributeFloat("damagemultiplier", 1f);
            float probMult = modifier.GetAttributeFloat("probabilitymultiplier", 1f);
            if (MathF.Abs(dmgMult * probMult - 1f) < 0.0001f) { continue; }

            // 与原版 Wearable.GetDamageModifierText 保持一致：取较低倍率换算为减伤（正值绿色）或增伤（负值红色）。
            int roundedValue = (int)MathF.Round((1f - MathF.Min(dmgMult, probMult)) * 100f);
            if (roundedValue == 0) { continue; }

            LineKind kind = roundedValue > 0 ? LineKind.Positive : LineKind.Negative;
            string percent = roundedValue > 0
                ? "-" + ValueFormatter.Number(roundedValue) + "%"
                : "+" + ValueFormatter.Number(-roundedValue) + "%";

            Identifier[] ids = modifier.GetAttributeIdentifierArray("afflictionidentifiers", Array.Empty<Identifier>());
            Identifier[] types = modifier.GetAttributeIdentifierArray("afflictiontypes", Array.Empty<Identifier>());

            if (ids.Length == 0 && types.Length == 0)
            {
                string label = Localization.Affliction(new Identifier("damage")) + " " + percent;
                if (seen.Add(label)) { segments.Add(new InfoSegment(label, kind)); }
                continue;
            }

            foreach (Identifier id in ids)
            {
                if (id.IsEmpty) { continue; }
                string label = Localization.Affliction(id) + " " + percent;
                if (seen.Add(label)) { segments.Add(new InfoSegment(label, kind)); }
            }

            foreach (Identifier type in types)
            {
                if (type.IsEmpty) { continue; }
                string label = Localization.Affliction(type) + " " + percent;
                if (seen.Add(label)) { segments.Add(new InfoSegment(label, kind)); }
            }
        }

        if (segments.Count == 0) { return false; }

        section.AddSegments(Localization.Field("defense"), segments, ValueFormatter.ListSeparator);
        return true;
    }

    private static void ExtractWearableCoverage(ContentXElement? element, InfoSection section)
    {
        if (element == null) { return; }

        bool hasEffectiveModifier = false;
        var nonFullSectors = new List<string>();
        var seenSectors = new HashSet<string>(StringComparer.Ordinal);

        foreach (ContentXElement modifier in element.GetChildElements("damagemodifier"))
        {
            float dmgMult = modifier.GetAttributeFloat("damagemultiplier", 1f);
            float probMult = modifier.GetAttributeFloat("probabilitymultiplier", 1f);
            if (MathF.Abs(dmgMult * probMult - 1f) < 0.0001f) { continue; }

            int roundedValue = (int)MathF.Round((1f - MathF.Min(dmgMult, probMult)) * 100f);
            if (roundedValue == 0) { continue; }

            hasEffectiveModifier = true;

            string rawSector = modifier.GetAttributeString("armorsector", string.Empty);
            if (TryParseArmorSector(rawSector, out float minDeg, out float maxDeg) && MathF.Abs(maxDeg - minDeg) < 359.5f)
            {
                string formatted = ValueFormatter.Range(ValueFormatter.Degrees(minDeg), ValueFormatter.Degrees(maxDeg));
                if (!string.IsNullOrEmpty(formatted) && seenSectors.Add(formatted))
                {
                    nonFullSectors.Add(formatted);
                }
            }
        }

        if (!hasEffectiveModifier) { return; }

        var limbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (ContentXElement sprite in element.GetChildElements("sprite"))
        {
            string limb = sprite.GetAttributeString("limb", string.Empty);
            if (!string.IsNullOrWhiteSpace(limb))
            {
                limbs.Add(limb.Trim());
            }
        }

        if (limbs.Count == 0)
        {
            string fallbackLimb = element.GetAttributeString("limbtype", string.Empty);
            if (!string.IsNullOrWhiteSpace(fallbackLimb))
            {
                foreach (string part in fallbackLimb.Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    string trimmed = part.Trim();
                    if (trimmed.Length > 0 && !string.Equals(trimmed, "None", StringComparison.OrdinalIgnoreCase))
                    {
                        limbs.Add(trimmed);
                    }
                }
            }
        }

        string regions = DescribeCoveredRegions(limbs);
        if (string.IsNullOrEmpty(regions)) { return; }

        if (nonFullSectors.Count > 0)
        {
            regions += " (" + string.Join(", ", nonFullSectors) + ")";
        }

        section.Add(Localization.Field("coverage"), regions);
    }

    private static bool TryParseArmorSector(string raw, out float minDeg, out float maxDeg)
    {
        minDeg = 0f;
        maxDeg = 360f;
        if (string.IsNullOrWhiteSpace(raw)) { return false; }

        string[] parts = raw.Split(',', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2) { return false; }

        return float.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out minDeg)
            && float.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out maxDeg);
    }

    private static string DescribeCoveredRegions(HashSet<string> limbs)
    {
        if (limbs.Count == 0) { return string.Empty; }

        bool head = limbs.Contains("Head");
        bool torso = limbs.Contains("Torso");
        bool waist = limbs.Contains("Waist");

        bool leftArmUpper = limbs.Contains("LeftArm") || limbs.Contains("LeftForearm");
        bool rightArmUpper = limbs.Contains("RightArm") || limbs.Contains("RightForearm");
        bool leftHand = limbs.Contains("LeftHand");
        bool rightHand = limbs.Contains("RightHand");
        bool leftArm = leftArmUpper || leftHand;
        bool rightArm = rightArmUpper || rightHand;

        bool leftLegUpper = limbs.Contains("LeftThigh") || limbs.Contains("LeftLeg");
        bool rightLegUpper = limbs.Contains("RightThigh") || limbs.Contains("RightLeg");
        bool leftFoot = limbs.Contains("LeftFoot");
        bool rightFoot = limbs.Contains("RightFoot");
        bool leftLeg = leftLegUpper || leftFoot;
        bool rightLeg = rightLegUpper || rightFoot;

        if (head && torso && waist && leftArm && rightArm && leftLeg && rightLeg)
        {
            return Localization.Text("coverage.fullbody", "Full body");
        }

        var parts = new List<string>();
        if (head) { parts.Add(Localization.Text("coverage.head", "Head")); }
        if (torso) { parts.Add(Localization.Text("coverage.torso", "Torso")); }
        if (waist) { parts.Add(Localization.Text("coverage.waist", "Waist")); }

        if (leftArm && rightArm)
        {
            parts.Add(!leftArmUpper && !rightArmUpper
                ? Localization.Text("coverage.hands", "Hands")
                : Localization.Text("coverage.arms", "Arms"));
        }
        else if (leftArm)
        {
            parts.Add(!leftArmUpper
                ? Localization.Text("coverage.lefthand", "Left hand")
                : Localization.Text("coverage.leftarm", "Left arm"));
        }
        else if (rightArm)
        {
            parts.Add(!rightArmUpper
                ? Localization.Text("coverage.righthand", "Right hand")
                : Localization.Text("coverage.rightarm", "Right arm"));
        }

        if (leftLeg && rightLeg)
        {
            parts.Add(!leftLegUpper && !rightLegUpper
                ? Localization.Text("coverage.feet", "Feet")
                : Localization.Text("coverage.legs", "Legs"));
        }
        else if (leftLeg)
        {
            parts.Add(!leftLegUpper
                ? Localization.Text("coverage.leftfoot", "Left foot")
                : Localization.Text("coverage.leftleg", "Left leg"));
        }
        else if (rightLeg)
        {
            parts.Add(!rightLegUpper
                ? Localization.Text("coverage.rightfoot", "Right foot")
                : Localization.Text("coverage.rightleg", "Right leg"));
        }

        return string.Join(", ", parts);
    }

    private static int CountSpawnedProjectiles(ContentXElement? element, ProjectileResolver.Resolved? resolved)
    {
        if (element == null || resolved == null) { return 0; }
        Identifier[] spawned = element.GetAttributeIdentifierArray("spawnwithid", Array.Empty<Identifier>());
        if (spawned.Length == 0) { return 0; }

        int count = 0;
        foreach (Identifier id in spawned)
        {
            if (id == resolved.Prefab.Identifier)
            {
                count++;
            }
            else if (ItemPrefab.Prefabs.TryGet(id, out ItemPrefab? target) && target != null && ProjectileResolver.For(target) != null)
            {
                count++;
            }
        }
        return count;
    }

    private static bool IsClosedAmmoContainer(ContentXElement? element, int pelletCount)
    {
        if (pelletCount > 0) { return true; }
        if (element == null) { return false; }
        return element.GetAttributeBool("hideitems", false) || !element.GetAttributeBool("drawinventory", true);
    }

    private static void ExtractLightElement(ContentXElement element, InfoSection section)
    {
        float range = element.GetAttributeFloat("range", 0f);
        if (range > 0f) { section.Add(Localization.Field("lightrange"), ValueFormatter.Meters(range)); }
    }

    private static void ExtractEngineElement(ContentXElement element, InfoSection section)
    {
        float maxForce = element.GetAttributeFloat("maxforce", 0f);
        if (maxForce > 0f) { section.Add(Localization.Field("thrust"), ValueFormatter.Number(maxForce)); }
    }

    private static void ExtractPumpElement(ContentXElement element, InfoSection section)
    {
        float maxFlow = element.GetAttributeFloat("maxflow", 0f);
        if (maxFlow > 0f) { section.Add(Localization.Field("pumpflow"), ValueFormatter.Number(maxFlow)); }
    }

    private static void ExtractRepairableElement(ContentXElement element, InfoSection section)
    {
        float threshold = element.GetAttributeFloat("repairthreshold", 0f);
        float deterioration = element.GetAttributeFloat("deteriorationspeed", 0f);
        if (threshold > 0f && threshold < 100f)
        {
            section.Add(Localization.Field("repairthreshold"), ValueFormatter.Percent(threshold / 100f));
        }
        if (deterioration > 0f)
        {
            section.Add(Localization.Field("deterioration"), ValueFormatter.Number(deterioration) + "/s");
        }
    }

    private static void ExtractAcceptedAmmo(ItemPrefab prefab, ItemDescriptor descriptor)
    {
        List<string> names = ProjectileResolver.AcceptedAmmo(prefab)
            .Select(p => Localization.Item(p.Identifier))
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct()
            .Take(4)
            .ToList();

        if (names.Count == 0) { return; }

        InfoSection ammo = descriptor.GetOrAddSection(
            Localization.Section("ammo"), SectionPriority.Basic, SectionGate.Always);
        ammo.Add(Localization.Field("acceptedammo"), string.Join(ValueFormatter.ListSeparator, names));
    }

    private static void ExtractTurret(Turret turret, ItemDescriptor descriptor, InfoSection section)
    {
        // 武器手感压成一行，方便横向比较，其余次要数值放在下面的「数据」段。
        var summary = new List<string>();
        if (turret.Reload > 0f) { summary.Add(Localization.Field("interval") + " " + ValueFormatter.Seconds(turret.Reload)); }
        if (turret.ProjectileCount > 1) { summary.Add(Localization.Field("projectiles") + " " + ValueFormatter.Number(turret.ProjectileCount)); }
        if (turret.ShotsPerBurst > 1) { summary.Add(Localization.Field("shotsperburst") + " " + ValueFormatter.Number(turret.ShotsPerBurst)); }
        if (turret.Spread > 0f) { summary.Add(Localization.Field("spread") + " " + ValueFormatter.Degrees(turret.Spread)); }
        if (!NearlyOne(turret.DamageMultiplier)) { summary.Add(Localization.Field("damagemodifier") + " " + ValueFormatter.Ratio(turret.DamageMultiplier)); }

        if (summary.Count > 0)
        {
            InfoSection effects = descriptor.GetOrAddSection(
                Localization.Section("effects"), SectionPriority.Effects, SectionGate.Always);
            effects.Add(Localization.Field("weapon"), string.Join(" | ", summary));
        }

        if (turret.DelayBetweenBursts > 0f) { section.Add(Localization.Field("burstdelay"), ValueFormatter.Seconds(turret.DelayBetweenBursts)); }
        if (turret.MaxChargeTime > 0f) { section.Add(Localization.Field("chargetime"), ValueFormatter.Seconds(turret.MaxChargeTime)); }
        if (turret.AIRange > 0f) { section.Add(Localization.Field("airange"), ValueFormatter.Meters(turret.AIRange)); }
        if (turret.MaxAngleOffset > 0f) { section.Add(Localization.Field("aimtolerance"), ValueFormatter.Degrees(turret.MaxAngleOffset)); }
        // 转向速度是角速度（弧度/秒），标成角度会误导，这里只给相对量级。
        if (turret.RotationSpeedHighSkill > 0f) { section.Add(Localization.Field("turnspeed"), ValueFormatter.Number(turret.RotationSpeedHighSkill) + " rad/s"); }

        ExtractPower(turret.Item, section);
        ExtractAmmoData(turret.Item, descriptor);
    }

    private static void ExtractRangedWeapon(RangedWeapon weapon, ItemDescriptor descriptor, InfoSection section)
    {
        InfoSection effects = descriptor.GetOrAddSection(
            Localization.Section("effects"), SectionPriority.Effects, SectionGate.Always);

        // 后坐力、散射、射程是选枪时最先看的三项，放在最上层单独成行，用强调色。
        effects.AddIfNotEmpty(Localization.Field("recoil"), DescribeRecoil(weapon), LineKind.Positive);
        effects.AddIfNotEmpty(Localization.Field("spread"), DescribeSpreadRange(weapon), LineKind.Positive);
        effects.AddIfNotEmpty(Localization.Field("firerange"), DescribeRange(weapon), LineKind.Positive);

        var summary = new List<string>();
        if (weapon.Reload > 0f) { summary.Add(Localization.Field("interval") + " " + ValueFormatter.Seconds(weapon.Reload)); }
        if (weapon.ProjectileCount > 1) { summary.Add(Localization.Field("projectiles") + " " + ValueFormatter.Number(weapon.ProjectileCount)); }
        if (!NearlyOne(weapon.WeaponDamageModifier)) { summary.Add(Localization.Field("damagemodifier") + " " + ValueFormatter.Ratio(weapon.WeaponDamageModifier)); }
        if (weapon.Penetration > 0f) { summary.Add(Localization.Field("penetration") + " " + ValueFormatter.Percent(weapon.Penetration)); }

        if (summary.Count > 0)
        {
            effects.Add(Localization.Field("weapon"), string.Join(" | ", summary));
        }

        if (weapon.ReloadNoSkill > 0f && !NearlyEqual(weapon.ReloadNoSkill, weapon.Reload))
        {
            section.Add(Localization.Field("intervalnoskill"), ValueFormatter.Seconds(weapon.ReloadNoSkill));
        }
        if (weapon.ReloadSkillRequirement > 0f) { section.Add(Localization.Field("reloadskill"), ValueFormatter.Number(weapon.ReloadSkillRequirement)); }
        if (weapon.MaxChargeTime > 0f) { section.Add(Localization.Field("chargetime"), ValueFormatter.Seconds(weapon.MaxChargeTime)); }
        if (!NearlyOne(weapon.DualWieldReloadTimePenaltyMultiplier)) { section.Add(Localization.Field("dualwieldreload"), ValueFormatter.Ratio(weapon.DualWieldReloadTimePenaltyMultiplier)); }
        if (weapon.DualWieldAccuracyPenalty > 0f) { section.Add(Localization.Field("dualwieldspread"), ValueFormatter.Degrees(weapon.DualWieldAccuracyPenalty)); }

        ExtractAmmoData(weapon.Item, descriptor);
        ExtractPower(weapon.Item, section);
    }

    /// <summary>
    /// 后坐力：发射冲量是武器与弹丸之和，弹丸那份要顺着容器找出来。
    /// 没有可解析的弹丸时武器自身的值仍然有意义，直接给。
    /// </summary>
    /// <summary>
    /// 优先解析武器当前已装填的弹药/弹匣，空枪时回退到原型默认弹药。
    /// </summary>
    private static ProjectileResolver.Resolved? ResolveLoadedProjectile(Item? weapon)
    {
        if (weapon == null) { return null; }

        foreach (Item contained in weapon.ContainedItems)
        {
            if (contained == null || contained.Removed) { continue; }
            ProjectileResolver.Resolved? resolved = ProjectileResolver.For(contained.Prefab);
            if (resolved != null) { return resolved; }

            if (contained.OwnInventory != null)
            {
                foreach (Item nested in contained.ContainedItems)
                {
                    if (nested == null || nested.Removed) { continue; }
                    resolved = ProjectileResolver.For(nested.Prefab);
                    if (resolved != null) { return resolved; }
                }
            }
        }

        return ProjectileResolver.For(weapon.Prefab);
    }

    private static string FormatWeaponSpread(float spread, float unskilledSpread, ProjectileResolver.Resolved? ammo)
    {
        float high = MathF.Max(spread, unskilledSpread);
        float avg = (spread + high) * 0.5f;
        bool hasWeaponSpread = avg > 0f;
        bool hasAmmoSpread = ammo != null && ammo.Spread > 0f;

        if (!hasWeaponSpread && !hasAmmoSpread) { return string.Empty; }

        string result = ValueFormatter.Degrees(avg);
        if (hasAmmoSpread)
        {
            string ammoName = Localization.Item(ammo!.Prefab.Identifier);
            result += ValueFormatter.Note(ammoName + ": " + ValueFormatter.Degrees(ammo.Spread));
        }
        return result;
    }

    private static string DescribeRecoil(RangedWeapon weapon)
    {
        float impulse = weapon.LaunchImpulse;
        ProjectileResolver.Resolved? resolved = ResolveLoadedProjectile(weapon.Item);
        if (resolved != null) { impulse += resolved.LaunchImpulse; }

        return impulse > 0f ? ValueFormatter.Number(impulse) : string.Empty;
    }

    private static string DescribeSpreadRange(RangedWeapon weapon)
        => FormatWeaponSpread(weapon.Spread, weapon.UnskilledSpread, ResolveLoadedProjectile(weapon.Item));

    private static string DescribeRange(RangedWeapon weapon)
    {
        ProjectileResolver.Resolved? resolved = ResolveLoadedProjectile(weapon.Item);
        if (resolved == null) { return string.Empty; }

        // hitscan 有明确最大射程；普通弹丸靠存活时间，换算成距离没有可靠依据，只给时间。
        if (resolved.HitScanMaxRange > 0f) { return ValueFormatter.Meters(resolved.HitScanMaxRange); }
        if (resolved.DeactivationTime > 0f) { return ValueFormatter.Seconds(resolved.DeactivationTime); }
        return string.Empty;
    }

    private static void ExtractProjectile(Projectile projectile, ItemDescriptor descriptor, InfoSection section)
    {
        AttackInfo attack = AttackInfo.FromAttack(projectile.Attack);
        attack.AppendNestedStatusEffects(projectile.Attack);
        if (!attack.HasDamage)
        {
            attack.AppendFromProjectileEffects(projectile.originalElement);
        }

        // 弹药的核心信息压成一行，玩家扫一眼就能比较不同弹药，而不是翻十来行。
        var summary = new List<string>();
        string damage = attack.DescribeDamage(buffs: false);
        if (!string.IsNullOrEmpty(damage)) { summary.Add(damage); }
        if (attack.Penetration > 0f) { summary.Add(Localization.Field("penetration") + " " + ValueFormatter.Percent(attack.Penetration)); }
        if (projectile.HitScanCount > 1) { summary.Add(Localization.Field("hits") + " " + ValueFormatter.Number(projectile.HitScanCount)); }

        if (summary.Count == 0 && projectile.Item?.Prefab != null)
        {
            ProjectileResolver.Resolved? resolved = ProjectileResolver.For(projectile.Item.Prefab);
            summary = SummarizeDamage(resolved);
            int shots = AmmoBox.ShotCount(projectile.Item);
            if (shots > 1) { summary.Add(Localization.Field("ammocount") + " " + ValueFormatter.Number(shots)); }
        }

        if (summary.Count > 0)
        {
            InfoSection effects = descriptor.GetOrAddSection(
                Localization.Section("effects"), SectionPriority.Effects, SectionGate.Always);
            effects.Add(Localization.Field("projectile"), string.Join(" | ", summary), LineKind.Negative);
        }

        if (attack.StructureDamage > 0f) { section.Add(Localization.Field("structuredamage"), ValueFormatter.Number(attack.StructureDamage)); }
        if (attack.ItemDamage > 0f) { section.Add(Localization.Field("itemdamage"), ValueFormatter.Number(attack.ItemDamage)); }
        if (attack.Force > 0f) { section.Add(Localization.Field("force"), ValueFormatter.Number(attack.Force)); }
        if (attack.SeverLimbsProbability > 0f) { section.Add(Localization.Field("severchance"), ValueFormatter.Percent(attack.SeverLimbsProbability)); }
        if (projectile.Spread > 0f) { section.Add(Localization.Field("spread"), ValueFormatter.Degrees(projectile.Spread)); }
        if (projectile.MaxTargetsToHit > 1) { section.Add(Localization.Field("maxtargets"), ValueFormatter.Number(projectile.MaxTargetsToHit)); }
        if (projectile.MaxStructuresToHit > 0) { section.Add(Localization.Field("maxwalls"), ValueFormatter.Number(projectile.MaxStructuresToHit)); }
        if (projectile.DeactivationTime > 0f) { section.Add(Localization.Field("lifetime"), ValueFormatter.Seconds(projectile.DeactivationTime)); }
        if (projectile.DoesStick)
        {
            // 没有持续时间时只表示「能粘住」，用文字而非符号，避免出现非 ASCII 记号。
            section.Add(Localization.Field("sticks"),
                projectile.StickDuration > 0f ? ValueFormatter.Seconds(projectile.StickDuration) : Localization.Text("value.yes", "yes"));
        }
    }

    /// <summary>
    /// 弹匣与弹药箱：把「能装什么」翻译成玩家真想知道的结论——打出去什么伤害、一盒能打几发。
    /// 原始的「耐久 -3.3」对玩家毫无意义，这里不再输出；容量数字同样不再单独列出。
    /// </summary>
    private static void ExtractContainer(ItemContainer container, ItemDescriptor descriptor)
    {
        Item? item = container.Item;
        ItemPrefab? prefab = item?.Prefab;
        if (item == null || prefab == null) { return; }

        // 武器、弹丸自身的容器归各自的处理逻辑管，这里跳过以免同一份数据出现两遍。
        if (item.GetComponent<RangedWeapon>() != null || item.GetComponent<Turret>() != null) { return; }
        Projectile? ownProjectile = item.GetComponent<Projectile>();
        if (ownProjectile?.Attack != null && ownProjectile.Attack.Afflictions.Count > 0) { return; }

        int shots = AmmoBox.ShotCount(item);
        ProjectileResolver.Resolved? resolved = ProjectileResolver.For(prefab);
        int pelletCount = CountSpawnedProjectiles(container.originalElement, resolved);
        bool isClosedAmmoContainer = container.HideItems || !container.DrawInventory || IsClosedAmmoContainer(container.originalElement, pelletCount);

        // 大容量容器是货架、柜子一类，能装好几种弹药，把其中某一种的伤害当成它的属性会误导；
        // 但像霰弹轨道炮弹这类封闭弹体容器内部装了多枚弹丸，属于弹药本身而非储物柜。
        if (shots <= 1 && (resolved == null || (container.Capacity > 2 && !isClosedAmmoContainer))) { return; }

        List<string> summary = SummarizeDamage(resolved);
        if (shots <= 1 && pelletCount > 1 && (resolved?.PelletCount ?? 1) <= 1)
        {
            summary.Add(Localization.Field("projectiles") + " " + ValueFormatter.Number(pelletCount));
        }
        if (shots > 1) { summary.Add(Localization.Field("ammocount") + " " + ValueFormatter.Number(shots)); }
        if (summary.Count == 0) { return; }

        InfoSection effects = descriptor.GetOrAddSection(
            Localization.Section("effects"), SectionPriority.Effects, SectionGate.Always);
        effects.Add(Localization.Field("projectile"), string.Join(" | ", summary), LineKind.Negative);
    }

    /// <summary>武器段：已装填就显示那发弹药的完整数据，空枪则退回可用弹药名称列表。</summary>
    private static void ExtractAmmoData(Item? weapon, ItemDescriptor descriptor)
    {
        if (weapon?.Prefab == null) { return; }

        InfoSection ammo = descriptor.GetOrAddSection(
            Localization.Section("ammo"), SectionPriority.Basic, SectionGate.Always);

        // 手上的枪通常已经装了弹匣，弹匣里面才是真正的弹丸，所以要往下一层看。
        foreach (Item contained in weapon.ContainedItems)
        {
            ProjectileResolver.Resolved? resolved = ProjectileResolver.For(contained.Prefab);
            if (resolved == null)
            {
                foreach (Item nested in contained.ContainedItems)
                {
                    resolved = ProjectileResolver.For(nested.Prefab);
                    if (resolved != null) { break; }
                }
            }
            if (resolved == null) { continue; }

            ammo.Add(Localization.Field("loadedammo"), Localization.Item(resolved.Prefab.Identifier));
            ammo.AddIfNotEmpty(Localization.Field("projectile"), string.Join(" | ", SummarizeDamage(resolved)), LineKind.Negative);
            return;
        }

        ExtractAcceptedAmmo(weapon.Prefab, descriptor);
    }

    private static List<string> SummarizeDamage(ProjectileResolver.Resolved? resolved)
    {
        var summary = new List<string>();
        if (resolved == null) { return summary; }

        string damage = resolved.Attack.DescribeDamage(buffs: false);
        if (!string.IsNullOrEmpty(damage)) { summary.Add(damage); }
        if (resolved.Attack.Penetration > 0f) { summary.Add(Localization.Field("penetration") + " " + ValueFormatter.Percent(resolved.Attack.Penetration)); }
        if (resolved.HitScanCount > 1) { summary.Add(Localization.Field("hits") + " " + ValueFormatter.Number(resolved.HitScanCount)); }
        if (resolved.PelletCount > 1) { summary.Add(Localization.Field("projectiles") + " " + ValueFormatter.Number(resolved.PelletCount)); }

        return summary;
    }

    private static void ExtractPowerContainer(PowerContainer power, InfoSection section)
    {
        if (power.Capacity > 0f) { section.Add(Localization.Field("batterycapacity"), ValueFormatter.Number(power.Capacity)); }
        if (power.MaxOutPut > 0f) { section.Add(Localization.Field("maxoutput"), ValueFormatter.Number(power.MaxOutPut)); }
    }

    private static void ExtractWearable(Wearable wearable, InfoSection section)
    {
        // 这个字段直接与潜水深度比较，本身就是米，不能再按像素换算。
        if (wearable.PressureProtection > 0f)
        {
            section.Add(Localization.Field("pressureprotection"), ValueFormatter.Number(wearable.PressureProtection) + "m", LineKind.Negative);
        }

        if (wearable.SkillModifiers.Count > 0)
        {
            string skills = string.Join(ValueFormatter.ListSeparator, wearable.SkillModifiers
                .Where(pair => MathF.Abs(pair.Value) > 0.0001f)
                .Select(pair => Localization.Skill(pair.Key) + " " + ValueFormatter.Signed(pair.Value)));
            section.AddIfNotEmpty(Localization.Field("skillbonus"), skills, LineKind.Positive);
        }

        // 伤害抗性由原版 AddTooltipInfo 输出，这里不重复；防护区域原版不显示，在所有界面常驻补齐。
        ExtractWearableCoverage(
            wearable.originalElement ?? wearable.Item?.Prefab?.ConfigElement?.GetChildElement("Wearable"),
            section);
    }

    private static void ExtractLight(LightComponent light, InfoSection section)
    {
        if (light.Range > 0f) { section.Add(Localization.Field("lightrange"), ValueFormatter.Meters(light.Range)); }
    }

    private static void ExtractEngine(Engine engine, InfoSection section)
    {
        if (engine.MaxForce > 0f) { section.Add(Localization.Field("thrust"), ValueFormatter.Number(engine.MaxForce)); }
    }

    private static void ExtractPump(Pump pump, InfoSection section)
    {
        if (pump.MaxFlow > 0f) { section.Add(Localization.Field("pumpflow"), ValueFormatter.Number(pump.MaxFlow)); }
    }

    private static void ExtractRepairable(Repairable repairable, InfoSection section)
    {
        if (repairable.RepairThreshold > 0f && repairable.RepairThreshold < 100f)
        {
            section.Add(Localization.Field("repairthreshold"), ValueFormatter.Percent(repairable.RepairThreshold / 100f));
        }
        if (repairable.DeteriorationSpeed > 0f)
        {
            section.Add(Localization.Field("deterioration"), ValueFormatter.Number(repairable.DeteriorationSpeed) + "/s");
        }
    }

    private static void ExtractMelee(ContentXElement element, ItemDescriptor descriptor, InfoSection section)
    {
        // 绷带、注射器这类物品也挂着 MeleeWeapon（用来实现“使用”动作），它们没有 Attack 子元素，
        // 此时连 reload 都不该当作攻击间隔输出。
        ContentXElement? attackElement = element.GetChildElement("Attack");
        if (attackElement == null) { return; }

        AttackInfo attack = AttackInfo.FromElement(attackElement);

        var summary = new List<string>();
        string damage = attack.DescribeDamage(buffs: false);
        if (!string.IsNullOrEmpty(damage)) { summary.Add(damage); }
        if (attack.Penetration > 0f) { summary.Add(Localization.Field("penetration") + " " + ValueFormatter.Percent(attack.Penetration)); }
        if (attack.Range > 0f) { summary.Add(Localization.Field("range") + " " + ValueFormatter.Meters(attack.Range)); }

        if (summary.Count > 0)
        {
            InfoSection effects = descriptor.GetOrAddSection(
                Localization.Section("effects"), SectionPriority.Effects, SectionGate.Always);
            effects.Add(Localization.Field("projectile"), string.Join(" | ", summary), LineKind.Negative);
        }

        if (attack.StructureDamage > 0f) { section.Add(Localization.Field("structuredamage"), ValueFormatter.Number(attack.StructureDamage)); }
        if (attack.ItemDamage > 0f) { section.Add(Localization.Field("itemdamage"), ValueFormatter.Number(attack.ItemDamage)); }
        if (attack.Force > 0f) { section.Add(Localization.Field("force"), ValueFormatter.Number(attack.Force)); }
        if (attack.SeverLimbsProbability > 0f) { section.Add(Localization.Field("severchance"), ValueFormatter.Percent(attack.SeverLimbsProbability)); }

        float reload = element.GetAttributeFloat("reload", 0f);
        if (reload > 0f) { section.Add(Localization.Field("interval"), ValueFormatter.Seconds(reload)); }
    }

    private static void ExtractThrowable(ContentXElement element, InfoSection section)
    {
        float force = element.GetAttributeFloat("throwforce", 0f);
        if (force > 0f) { section.Add(Localization.Field("throwforce"), ValueFormatter.Number(force)); }
    }

    private static void ExtractPower(Item? item, InfoSection section)
    {
        if (item == null) { return; }

        // 部分设备的耗电是运行时按负载变化的，PowerConsumption 只是配置里的静态值，为 0 时不显示。
        Powered? powered = item.GetComponent<Powered>();
        if (powered != null && powered.PowerConsumption > 0f)
        {
            section.Add(Localization.Field("powerusage"), ValueFormatter.Number(powered.PowerConsumption) + "/s");
        }
    }

    private static bool NearlyOne(float value) => MathF.Abs(value - 1f) < 0.0001f;

    private static bool NearlyEqual(float a, float b) => MathF.Abs(a - b) < 0.0001f;
}
