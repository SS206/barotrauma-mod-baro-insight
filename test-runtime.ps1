#Requires -Version 7.4
# Use isolated in-memory game objects. The game and other mods do not need to be running.
param([string]$GameDir = $env:BAROTRAUMA_DIR, [string]$TsmDir)
$ErrorActionPreference = 'Stop'
if (!$GameDir) { $GameDir = Join-Path ${env:ProgramFiles(x86)} 'Steam/steamapps/common/Barotrauma' }
if (!$TsmDir) { $TsmDir = Join-Path $GameDir '../../workshop/content/602960/2852411866' }
[void][Reflection.Assembly]::LoadFrom((Join-Path $GameDir 'Barotrauma.dll'))
$assembly = [Reflection.Assembly]::LoadFrom((Join-Path $PSScriptRoot 'Package/bin/Client/BaroInsightClient.dll'))
$reader = $assembly.GetType('BaroInsight.Data.RuntimeItemReader', $true)
function New-Detached([type]$type) {
    [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($type)
}
function Set-TestField($target, $name, $value) {
    $type = $target.GetType()
    while ($type) {
        $field = $type.GetField($name, 'Instance,Public,NonPublic')
        if ($field) {
            $field.SetValue($target, $value)
            return
        }
        $type = $type.BaseType
    }
    throw "Missing field $name"
}
function New-TestItem([Xml.Linq.XElement]$xml) {
    $item = New-Detached ([Barotrauma.Item])
    $prefab = New-Detached ([Barotrauma.ItemPrefab])
    Set-TestField $prefab Identifier ([Barotrauma.Identifier]::new($xml.Attribute('identifier').Value))
    Set-TestField $prefab '<ConfigElement>k__BackingField' ([Barotrauma.ContentXElement]::new($null, $xml))
    Set-TestField $item Prefab $prefab
    Set-TestField $item componentsByType ([Collections.Generic.Dictionary[type,Collections.Generic.List[Barotrauma.Items.Components.ItemComponent]]]::new())
    Set-TestField $item components ([Collections.Generic.List[Barotrauma.Items.Components.ItemComponent]]::new())
    Set-TestField $item OwnInventories ([Collections.Immutable.ImmutableArray[Barotrauma.ItemInventory]]::Empty)
    Set-TestField $item '<ConditionPercentage>k__BackingField' ([single]100)
    Set-TestField $item condition ([single]100)
    Set-TestField $item tags ([Collections.Generic.HashSet[Barotrauma.Identifier]]::new())
    $item
}
function Add-TestComponent($item, [type]$type) {
    $component = New-Detached $type
    Set-TestField $component item $item
    $map = [Barotrauma.Item].GetField('componentsByType', 52).GetValue($item)
    if (!$map.ContainsKey($type)) { $map[$type] = [Collections.Generic.List[Barotrauma.Items.Components.ItemComponent]]::new() }
    $map[$type].Add($component)
    $item.Components.Add($component)
    $component
}
function Add-TestSlot($item, $child, [bool]$active) {
    $container = Add-TestComponent $item ([Barotrauma.Items.Components.ItemContainer])
    $inventory = New-Detached ([Barotrauma.ItemInventory])
    $slot = [Barotrauma.Inventory+ItemSlot]::new($inventory)
    $items = [Barotrauma.Inventory+ItemSlot].GetField('items', 52).GetValue($slot)
    $items.Add($child)
    Set-TestField $inventory capacity 1
    Set-TestField $inventory slots ([Barotrauma.Inventory+ItemSlot[]]@($slot))
    Set-TestField $inventory allItemsBuffer ([Collections.Generic.Stack[Collections.Generic.List[Barotrauma.Item]]]::new())
    Set-TestField $container Inventory $inventory
    $related = New-Detached ([Barotrauma.RelatedItem])
    $empty = [Collections.Immutable.ImmutableHashSet[Barotrauma.Identifier]]::Empty
    Set-TestField $related '<ExcludedIdentifiers>k__BackingField' $empty
    Set-TestField $related '<Identifiers>k__BackingField' ($empty.Add($child.Prefab.Identifier))
    Set-TestField $related SetActive $active
    $relatedList = [Collections.Generic.List[Barotrauma.RelatedItem]]::new()
    $relatedList.Add($related)
    $restrictionType = $container.GetType().GetNestedType('SlotRestrictions', 48)
    $restriction = $restrictionType.GetConstructors(52)[0].Invoke(@(1,$relatedList,$false))
    $arrayType = $container.GetType().GetField('slotRestrictions',52).FieldType
    $restrictions = $arrayType.GetField('Empty').GetValue($null).Add($restriction)
    Set-TestField $container slotRestrictions $restrictions
    if (!$item.OwnInventory) { Set-TestField $item ownInventory $inventory }
    Set-TestField $item OwnInventories ($item.OwnInventories.Add($inventory))
    return $related
}

function Read-Preview($item) {
    $reader.GetMethod('Capture').Invoke($null, @($item))
}
$root = New-TestItem ([Xml.Linq.XElement]::Parse('<Item identifier="test"><RangedWeapon reload="1" spread="6" unskilledspread="14"/></Item>'))
$component = Add-TestComponent $root ([Barotrauma.Items.Components.RangedWeapon])
$component.Spread = 6
$component.UnskilledSpread = 14
$component.Reload = 1
$component.ReloadNoSkill = 1
$component.ProjectileCount = 1
Set-TestField $component '<WeaponDamageModifier>k__BackingField' ([single]1)
Set-TestField $component '<DualWieldReloadTimePenaltyMultiplier>k__BackingField' ([single]1)
Set-TestField $component suitableProjectiles ([Collections.Generic.HashSet[Barotrauma.Identifier]]::new())

function Assert-Preview($preview, $label, $expected) {
    $line = $preview.Sections.Lines | Where-Object Label -eq $label
    if (!$line -or $line.Value -ne $expected) { throw "$label expected '$expected', got '$($line.Value)'" }
}

# Exercise the game's real lookup methods without spawning anything in a running session.
$initial = Read-Preview $root
Assert-Preview $initial 'field.spread' '10°'
Assert-Preview $initial 'field.interval' '1s'
if (!$initial.Matches((Read-Preview $root))) { throw 'Unstable preview' }

$cache = $assembly.GetType('BaroInsight.Data.DescriptorCache')
$entry = $cache.GetNestedType('CachedEntry',48)
$fingerprint = $cache.GetMethod('ComputeFingerprint',[Reflection.BindingFlags]'NonPublic,Static').Invoke($null,@($root))
$descriptor = [Activator]::CreateInstance($assembly.GetType('BaroInsight.Data.ItemDescriptor'))
$baseline = [Activator]::CreateInstance($entry, @($false,$fingerprint,$initial,$descriptor))
$cache.GetField('instanceCache',40).GetValue($null).Add($root,$baseline)
$needsRefresh = $cache.GetMethod('NeedsRefresh')
if ($needsRefresh.Invoke($null, @($root,$false))) { throw 'Redundant invalidation' }
$component.ProjectileCount = 2
if (!$needsRefresh.Invoke($null, @($root,$false))) { throw 'First sample missed instance change' }
$component.ProjectileCount = 1
$component.Reload = 0.8
Assert-Preview (Read-Preview $root) 'field.interval' '0.8s (runtime.base 1s)'
$component.Reload = 1

$quality = Add-TestComponent $root ([Barotrauma.Items.Components.Quality])
Set-TestField $quality qualityLevel 1
$stats = [Collections.Generic.Dictionary[Barotrauma.Items.Components.Quality+StatType,single]]::new()
$stats.Add('FiringRateMultiplier', 0.25)
$stats.Add('FirepowerMultiplier', 0.1)
Set-TestField $quality statValues $stats
$improved = Read-Preview $root
Assert-Preview $improved 'field.interval' '0.8s (runtime.base 1s)'
Assert-Preview $improved 'field.damagemodifier' 'x1.1 (runtime.base x1)'
Set-TestField $quality qualityLevel 0

$xml = [Xml.Linq.XElement]::Parse(@'
<Item identifier="previewPart">
  <Holdable><TSMWeaponAttachment>
    <Rule key="standing" crouching="false" mincondition="5">
      <Stat type="RangedSpreadReduction" value="0.25"/>
      <Stat type="RangedAttackSpeed" value="0.25"/>
      <Stat type="AttackMultiplier" value="0.2"/>
    </Rule>
    <Rule key="conditional" crouching="true"><Stat type="MovementSpeed" value="-0.3"/></Rule>
  </TSMWeaponAttachment></Holdable>
</Item>
'@)
$part = New-TestItem $xml
$enabled = Add-TestSlot $root $part $false
if (!$initial.Matches((Read-Preview $root))) { throw 'Inactive slot applied' }
Set-TestField $enabled SetActive $true
$preview = Read-Preview $root
Assert-Preview $preview 'field.spread' '8° (runtime.base 10°)'
Assert-Preview $preview 'field.interval' '0.8s (runtime.base 1s)'
Assert-Preview $preview 'field.damagemodifier' 'x1.2 (runtime.base x1)'
if (!($preview.Sections.Lines.Label -match 'runtime.crouch')) { throw 'Missing alternate conditions' }
$other = New-TestItem ([Xml.Linq.XElement]::Parse($xml.ToString().Replace('previewPart','secondPart')))
$second = Add-TestSlot $root $other $true
Assert-Preview (Read-Preview $root) 'field.spread' '8° (runtime.base 10°)'
Set-TestField $second SetActive $false
Set-TestField $part '<ConditionPercentage>k__BackingField' ([single]5)
Assert-Preview (Read-Preview $root) 'field.spread' '10°'
Set-TestField $part '<ConditionPercentage>k__BackingField' ([single]5.01)
Assert-Preview (Read-Preview $root) 'field.spread' '8° (runtime.base 10°)'
Set-TestField $enabled SetActive $false
Set-TestField $second SetActive $true
if ($preview.Matches((Read-Preview $root))) { throw 'Source change missed' }
Set-TestField $second SetActive $false

# A rule may depend on a child in a specific slot without being active in other poses.
$conditionalRoot = New-TestItem ([Xml.Linq.XElement]::Parse(@'
<Item identifier="conditionalRoot"><RangedWeapon reload="1"/>
  <Holdable><TSMWeaponAttachment>
    <Rule key="slot" required="previewPart" requiredslot="0" selectedempty="true" canrun="1">
      <Stat type="RangedAttackSpeed" value="0.25"/>
    </Rule>
    <Rule key="otherSlot" required="previewPart" requiredslot="1"><Stat type="RangedAttackSpeed" value="1"/></Rule>
    <Rule key="noRun" canrun="0"><Stat type="RangedAttackSpeed" value="-0.5"/></Rule>
  </TSMWeaponAttachment></Holdable>
</Item>
'@))
$conditionalComponent = Add-TestComponent $conditionalRoot ([Barotrauma.Items.Components.RangedWeapon])
$conditionalComponent.Reload = 1
Set-TestField $conditionalComponent suitableProjectiles ([Collections.Generic.HashSet[Barotrauma.Identifier]]::new())
Assert-Preview (Read-Preview $conditionalRoot) 'field.interval' '1s'
$null = Add-TestSlot $conditionalRoot (New-TestItem $xml) $false
$conditional = Read-Preview $conditionalRoot
Assert-Preview $conditional 'field.interval' '0.8s (runtime.base 1s)'
if (!($conditional.Sections.Lines.Label -match 'runtime.norun') -or
    !($conditional.Sections.Lines.Label -match 'previewPart.*runtime.idle')) { throw 'Missing condition labels' }

$mag = New-TestItem ([Xml.Linq.XElement]::Parse('<Item identifier="previewContainer"><ItemContainer/></Item>'))
$round = New-TestItem ([Xml.Linq.XElement]::Parse('<Item identifier="previewChild"><Projectile/></Item>'))
$proj = Add-TestComponent $round ([Barotrauma.Items.Components.Projectile])
$proj.LaunchImpulse = 5
$proj.Spread = 3
$null = Add-TestSlot $mag $round $true
$null = Add-TestSlot $root $mag $true
$loaded = Read-Preview $root
Assert-Preview $loaded 'field.loadedammo' 'previewChild'
Assert-Preview $loaded 'field.recoil' '5 (runtime.base 0)'
Assert-Preview $loaded 'section.ammo / field.spread' '3° (runtime.base 0°)'
$proj.Spread = 4
if ($loaded.Matches((Read-Preview $root))) { throw 'Missed nested instance change' }
# Verify an engine-applied assignment is attributed once even on a slot without a script rule.
$effectXml = [Xml.Linq.XElement]::Parse('<StatusEffect type="OnContaining" target="This" setvalue="true" penetration="0.18"/>')
$effect = [Barotrauma.StatusEffect]::Load([Barotrauma.ContentXElement]::new($null,$effectXml), 'test')
$effects = [Collections.Generic.List[Barotrauma.StatusEffect]]::new()
$effects.Add($effect)
Set-TestField $enabled StatusEffects $effects
Set-TestField $component '<Penetration>k__BackingField' ([single]0.18)
$assigned = Read-Preview $root
Assert-Preview $assigned 'field.penetration' '18% (runtime.base 0%)'
Assert-Preview $assigned 'previewPart' 'field.penetration 18%'
$effects.Clear()
Set-TestField $component '<Penetration>k__BackingField' ([single]0)

$display = [Activator]::CreateInstance($assembly.GetType('BaroInsight.Data.ItemDescriptor'))
$preview.Append($root.Prefab, $display)
if ($display.OrderedSections($false,$false).Title -contains 'runtime.sources') { throw 'Shift details leaked' }
if ($display.OrderedSections($true,$false).Title -notcontains 'runtime.conditions') { throw 'Shift detail missing' }
$comparison = $display.Sections.Lines | Where-Object Label -eq 'field.spread'
if ($comparison.Segments[0].Kind -ne 'Positive' -or $comparison.Segments[1].Kind -ne 'Neutral') { throw 'Comparison color mismatch' }
Write-Host 'Runtime preview checks passed.'
$values = $reader.GetNestedType('Values', 48)
$vanilla = 0
foreach ($file in Get-ChildItem (Join-Path $GameDir 'Content/Items') -Recurse -Filter '*.xml') {
    if (!(Select-String -LiteralPath $file.FullName -SimpleMatch '<RangedWeapon' -Quiet)) { continue }
    $doc = [Xml.Linq.XDocument]::Load($file.FullName)
    foreach ($element in $doc.Descendants() | Where-Object { $_.Name.LocalName -eq 'RangedWeapon' }) {
        $node = [Barotrauma.ContentXElement]::new($null,$element)
        $data = $values.GetMethod('FromXml').Invoke($null,@($node))
        if (![float]::IsFinite($data.MeanSpread)) { throw "Invalid preview in $file" }
        $vanilla++
    }
}
if (!$vanilla) { throw 'No vanilla fixtures found' }
Write-Host "Vanilla component definitions checked: $vanilla"

if (Test-Path -LiteralPath $TsmDir) {
    $provider = $assembly.GetType('BaroInsight.Data.TsmAttachmentProvider')
    $ruleCount = 0
    $emptyCount = 0
    foreach ($file in Get-ChildItem (Join-Path $TsmDir 'items/weapons') -Recurse -Filter '*.xml') {
        if (!(Select-String -LiteralPath $file.FullName -SimpleMatch '<TSMWeaponAttachment' -Quiet)) { continue }
        $doc = [Xml.Linq.XDocument]::Load($file.FullName)
        foreach ($node in $doc.Descendants('TSMWeaponAttachment')) {
            $itemXml = $node.Parent.Parent
            $parsed = $provider.GetMethod('Parse',[Reflection.BindingFlags]'NonPublic,Static').Invoke($null,@([Barotrauma.ContentXElement]::new($null,$itemXml)))
            $definitions = @($node.Elements('Rule'))
            if ($parsed.Count -ne $definitions.Count) { throw "Missing rules in $file" }
            for ($i = 0; $i -lt $parsed.Count; $i++) {
                $rule = $parsed[$i]
                $definition = $definitions[$i]
                if ($rule.Stats.Count -ne @($definition.Elements('Stat')).Count) { throw "Missing stats in $file" }
                if (!$rule.Stats.Count -and !$rule.Extras.Count -and !$rule.SpreadScale) {
                    if ($definition.HasElements -or @($definition.Attributes()).Count -gt 1) {
                        throw "No effect parsed for $($rule.Key) in $file"
                    }
                    $emptyCount++
                }
            }
            $ruleCount += $parsed.Count
            if ($itemXml.Attribute('identifier').Value -eq 'tsm_grip_mounts') {
                $attachment = New-TestItem $itemXml
                $null = Add-TestSlot $root $attachment $true
                $actual = Read-Preview $root
                Assert-Preview $actual 'field.spread' '8.33° (runtime.base 10°)'
                if (!($actual.Sections.Lines.Label -match 'runtime.crouch')) { throw 'Conditional rule missing' }
                $verified = $true
            }
        }
    }
    if (!$verified) { throw 'Missing TSM conditional fixture' }
    Write-Host "TSM rules checked: $ruleCount (key only: $emptyCount)"
} else {
    Write-Host 'TSM fixtures skipped (optional package not installed).'
}
