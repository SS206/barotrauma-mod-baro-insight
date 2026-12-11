using System;
using System.Collections.Generic;
using System.Linq;
using Barotrauma;
using Barotrauma.Items.Components;

namespace ItemInsight.Data;

internal static class ItemLevelExtractor
{
    public static void Extract(Item item, ItemDescriptor descriptor, bool modding)
    {
        ItemPrefab? prefab = item.Prefab;
        if (prefab == null) { return; }

        ExtractCrafting(prefab, descriptor);
        ExtractRequirements(item, descriptor);
        ExtractTreatments(prefab, descriptor);
        if (modding) { ExtractModdingInfo(prefab, descriptor); }
    }

    /// <summary>
    /// 这个物品能治哪些创伤。原版与精神创伤都用 SuitableTreatment 声明，
    /// 但游戏只提供「物品 → 某创伤适配度」的单向查询，只能反查。
    /// </summary>
    private static void ExtractTreatments(ItemPrefab prefab, ItemDescriptor descriptor)
    {
        IReadOnlyList<(Identifier Id, float Suitability)> treatments = TreatmentLookup.For(prefab);
        if (treatments.Count == 0) { return; }

        InfoSection effects = descriptor.GetOrAddSection(
            Localization.Section("effects"), SectionPriority.Effects, SectionGate.Always);

        List<string> parts = treatments
            .OrderByDescending(t => t.Suitability)
            .Select(t => Localization.Affliction(t.Id) + " " + ValueFormatter.Number(t.Suitability))
            .ToList();

        effects.Add(Localization.Field("treats"), string.Join(ValueFormatter.ListSeparator, parts), LineKind.Positive);
    }

    /// <summary>商店等界面没有 Item 实例，只能按原型输出能脱离实例得到的那部分。</summary>
    public static void ExtractFromPrefab(ItemPrefab prefab, ItemDescriptor descriptor, bool modding)
    {
        ExtractCrafting(prefab, descriptor);
        ExtractTreatments(prefab, descriptor);
        if (modding) { ExtractModdingInfo(prefab, descriptor); }
    }

    /// <summary>制造与拆解只在按住情境键时出现。</summary>
    private static void ExtractCrafting(ItemPrefab prefab, ItemDescriptor descriptor)
    {
        if (prefab.FabricationRecipes != null && prefab.FabricationRecipes.Count > 0)
        {
            InfoSection crafting = descriptor.GetOrAddSection(
                Localization.Section("crafting"), SectionPriority.Crafting, SectionGate.ShiftHeld);

            foreach (FabricationRecipe recipe in prefab.FabricationRecipes.Values)
            {
                string fabricator = !recipe.SuitableFabricatorIdentifiers.IsDefaultOrEmpty
                    ? string.Join(", ", recipe.SuitableFabricatorIdentifiers.Select(Localization.Item))
                    : Localization.Text("anyfabricator", "Fabricator");

                crafting.Add(Localization.Field("fabricator"), ValueFormatter.Join(
                    fabricator,
                    recipe.RequiredTime > 0f ? ValueFormatter.Seconds(recipe.RequiredTime) : string.Empty,
                    recipe.Amount > 1 ? "x" + ValueFormatter.Number(recipe.Amount) : string.Empty));

                if (!recipe.RequiredSkills.IsDefaultOrEmpty)
                {
                    crafting.Add(Localization.Field("requiredskill"), string.Join(ValueFormatter.ListSeparator,
                        recipe.RequiredSkills.Select(s => Localization.Skill(s.Identifier) + " " + ValueFormatter.Number(s.Level))));
                }

                if (!recipe.RequiredItems.IsDefaultOrEmpty)
                {
                    crafting.Add(Localization.Field("requiredmaterial"),
                        string.Join(ValueFormatter.ListSeparator, recipe.RequiredItems.Select(DescribeRequiredItem).Where(s => !string.IsNullOrEmpty(s))));
                }
            }
        }

        if (prefab.AllowDeconstruct && !prefab.DeconstructItems.IsDefaultOrEmpty)
        {
            InfoSection crafting = descriptor.GetOrAddSection(
                Localization.Section("crafting"), SectionPriority.Crafting, SectionGate.ShiftHeld);

            List<string> outputs = prefab.DeconstructItems
                .Select(d => d.Amount > 1
                    ? Localization.Item(d.ItemIdentifier) + " x" + ValueFormatter.Number(d.Amount)
                    : Localization.Item(d.ItemIdentifier))
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .ToList();

            if (outputs.Count > 0) { crafting.Add(Localization.Field("deconstruct"), string.Join(ValueFormatter.ListSeparator, outputs)); }
        }

        // 反向数据：这个物品自己能被哪些东西拆出来，拆解表只记在产出侧。
        string sources = DeconstructSourceCache.Describe(DeconstructSourceCache.For(prefab.Identifier));
        if (!string.IsNullOrWhiteSpace(sources))
        {
            InfoSection crafting = descriptor.GetOrAddSection(
                Localization.Section("crafting"), SectionPriority.Crafting, SectionGate.ShiftHeld);
            crafting.Add(Localization.Field("deconstructsource"), sources);
        }
    }

    // 对齐原版 Fabricator 显示逻辑：优先 OverrideHeader，按标签声明时解析为对应物品名或标签翻译，避免裸 tag。
    private static string DescribeRequiredItem(FabricationRecipe.RequiredItem required)
    {
        string name = Localization.StripRichText(required.OverrideHeader?.Value).Trim();

        if (string.IsNullOrWhiteSpace(name))
        {
            if (required is FabricationRecipe.RequiredItemByTag tagged)
            {
                name = DescribeTaggedRequiredItem(tagged);
            }
            else
            {
                name = Localization.StripRichText(required.FirstMatchingPrefab?.Name.Value).Trim();
                if (string.IsNullOrWhiteSpace(name) && required is FabricationRecipe.RequiredItemByIdentifier byId)
                {
                    name = Localization.Item(byId.ItemPrefabIdentifier);
                }
                if (string.IsNullOrWhiteSpace(name) && !required.DefaultItem.IsEmpty)
                {
                    name = Localization.Item(required.DefaultItem);
                }
            }
        }

        if (string.IsNullOrWhiteSpace(name)) { return string.Empty; }
        return required.Amount > 1 ? name + " x" + ValueFormatter.Number(required.Amount) : name;
    }

    private static string DescribeTaggedRequiredItem(FabricationRecipe.RequiredItemByTag tagged)
    {
        List<ItemPrefab> visible = tagged.ItemPrefabs
            .Where(ip => ip != null && !ip.HideInMenus)
            .OrderBy(ip => ip.DefaultPrice?.Price ?? 0)
            .ToList();

        IEnumerable<ItemPrefab> candidates = visible.Count > 0
            ? visible
            : tagged.ItemPrefabs.Where(ip => ip != null);

        List<string> names = candidates
            .Select(ip => Localization.StripRichText(ip.Name.Value).Trim())
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct()
            .ToList();

        if (names.Count == 1) { return names[0]; }
        if (names.Count == 2) { return names[0] + ValueFormatter.NestSeparator + names[1]; }

        string byItemTag = Localization.StripRichText(TextManager.Get("itemtag." + tagged.Tag).Value).Trim();
        if (!string.IsNullOrWhiteSpace(byItemTag)) { return byItemTag; }

        string byEntityName = Localization.StripRichText(TextManager.Get("entityname." + tagged.Tag).Value).Trim();
        if (!string.IsNullOrWhiteSpace(byEntityName)) { return byEntityName; }

        if (names.Count > 2)
        {
            if (!tagged.DefaultItem.IsEmpty)
            {
                string defaultName = Localization.Item(tagged.DefaultItem);
                if (!string.IsNullOrWhiteSpace(defaultName)) { return defaultName + " ..."; }
            }
            return names[0] + ValueFormatter.NestSeparator + names[1] + " ...";
        }

        return tagged.Tag.Value;
    }

    private static void ExtractRequirements(Item item, ItemDescriptor descriptor)
    {
        var skills = new List<string>();
        var items = new List<string>();

        foreach (ItemComponent component in item.Components)
        {
            foreach (Skill skill in component.RequiredSkills)
            {
                string text = Localization.Skill(skill.Identifier) + " " + ValueFormatter.Number(skill.Level);
                if (!skills.Contains(text)) { skills.Add(text); }
            }

            if (component.RequiredItems == null) { continue; }

            foreach (KeyValuePair<RelatedItem.RelationType, List<RelatedItem>> group in component.RequiredItems)
            {
                string relation = Localization.Text("relation." + group.Key.ToString().ToLowerInvariant(), group.Key.ToString());
                foreach (RelatedItem related in group.Value)
                {
                    string names = string.Join(", ", related.Identifiers.Select(Localization.Item).Where(s => !string.IsNullOrEmpty(s)));
                    if (string.IsNullOrWhiteSpace(names)) { continue; }
                    string text = relation + " " + names;
                    if (!items.Contains(text)) { items.Add(text); }
                }
            }
        }

        if (skills.Count == 0 && items.Count == 0) { return; }

        InfoSection requirements = descriptor.GetOrAddSection(
            Localization.Section("requirements"), SectionPriority.Requirements, SectionGate.ShiftHeld);

        if (skills.Count > 0) { requirements.Add(Localization.Field("requiredskill"), string.Join(ValueFormatter.ListSeparator, skills)); }
        foreach (string text in items) { requirements.Add(Localization.Field("requireditem"), text); }
    }

    private static void ExtractModdingInfo(ItemPrefab prefab, ItemDescriptor descriptor)
    {
        InfoSection properties = descriptor.GetOrAddSection(
            Localization.Section("properties"), SectionPriority.Modding, SectionGate.Modding);

        // 分类是标志枚举，组合值直接转字符串会得到 "Material, Legacy" 这种查不到标签的形式，取第一个有效位即可。
        string categoryName = Enum.GetValues<MapEntityCategory>()
            .Where(c => c != MapEntityCategory.None && prefab.Category.HasFlag(c))
            .Select(c => c.ToString())
            .FirstOrDefault() ?? "None";
        properties.Add(Localization.Field("category"), Localization.Text("category." + categoryName.ToLowerInvariant(), categoryName));

        if (prefab.Tags != null && prefab.Tags.Any())
        {
            properties.Add(Localization.Field("tags"), string.Join(", ", prefab.Tags.Select(t => t.Value).OrderBy(t => t).Take(12)));
        }

        if (prefab.MaxStackSize > 1)
        {
            string value = ValueFormatter.Number(prefab.MaxStackSize);
            if (prefab.MaxStackSizeCharacterInventory > 0 && prefab.MaxStackSizeCharacterInventory != prefab.MaxStackSize)
            {
                value += " (" + ValueFormatter.Number(prefab.MaxStackSizeCharacterInventory) + ")";
            }
            properties.Add(Localization.Field("stacksize"), value);
        }

        if (prefab.DefaultPrice != null && prefab.DefaultPrice.Price > 0)
        {
            properties.Add(Localization.Field("price"), ValueFormatter.Number(prefab.DefaultPrice.Price));
        }

        properties.Add(Localization.Field("identifier"), prefab.Identifier.Value);
    }
}
