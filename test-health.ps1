#Requires -Version 7.4
# Run in a fresh pwsh process. No game window, package installation or save files required.
param([string]$GameDir = $env:BAROTRAUMA_DIR)
$ErrorActionPreference = "Stop"
if (!$GameDir) { $GameDir = Join-Path ${env:ProgramFiles(x86)} 'Steam/steamapps/common/Barotrauma' }
[void][Reflection.Assembly]::LoadFrom((Join-Path $GameDir 'Barotrauma.dll'))
$plugin = [Reflection.Assembly]::LoadFrom((Join-Path $PSScriptRoot 'Package/bin/Client/ItemInsightClient.dll'))
$extractor = $plugin.GetType('ItemInsight.Data.AfflictionEffectExtractor', $true)
$render = $plugin.GetType('ItemInsight.HealthTooltips', $true).GetMethod('Render', [Reflection.BindingFlags]'Static,NonPublic')
$tooltip = [Barotrauma.CharacterHealth].GetField('afflictionTooltip', 'Instance,NonPublic')
if ($tooltip.FieldType -ne [Barotrauma.GUIListBox]) { throw 'Health tooltip API changed' }

function Read-AfflictionFile($name) {
    $file = Get-ChildItem (Join-Path $GameDir 'Content') -Recurse -Filter $name | Select-Object -First 1
    [System.Xml.Linq.XDocument]::Load($file.FullName)
}

# Only allocate detached test objects. The full constructors require an active game session.
function New-Fixture([type]$type) {
    [System.Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($type)
}

function Set-FixtureField($target, $name, $value) {
    $target.GetType().GetField($name, 'Instance,Public,NonPublic').SetValue($target, $value)
}

function Get-HealthText($element, [single]$strength, [bool]$expanded) {
    $prefab = New-Fixture ([Barotrauma.AfflictionPrefab])
    $stages = [Collections.Generic.List[Barotrauma.AfflictionPrefab+Effect]]::new()
    $periods = [Collections.Generic.List[Barotrauma.AfflictionPrefab+PeriodicEffect]]::new()
    Set-FixtureField $prefab configElement ([Barotrauma.ContentXElement]::new($null, $element))
    Set-FixtureField $prefab effects $stages
    Set-FixtureField $prefab periodicEffects $periods
    foreach ($row in $element.Elements("PeriodicEffect")) {
        $periods.Add([Barotrauma.AfflictionPrefab+PeriodicEffect]::new([Barotrauma.ContentXElement]::new($null, $row), "test"))
    }
    foreach ($row in $element.Elements("Effect")) {
        $stage = [Barotrauma.AfflictionPrefab+Effect]::new([Barotrauma.ContentXElement]::new($null, $row), "test")
        $stages.Add($stage)
        # The offline prefab registry is empty. Supply the referenced test effects explicitly.
        foreach ($trigger in $stage.StatusEffects) {
            if ($trigger.Type -eq 'OnDamaged') {
                $xml = $row.Element('StatusEffect').Element('Affliction')
                $child = New-Fixture ([Barotrauma.Affliction])
                $buff = New-Fixture ([Barotrauma.AfflictionPrefab])
                Set-FixtureField $buff IsBuff $true
                Set-FixtureField $child Prefab $buff
                Set-FixtureField $child _strength ([single]$xml.Attribute('amount').Value)
                Set-FixtureField $child '<Identifier>k__BackingField' ([Barotrauma.Identifier]::new($xml.Attribute('identifier').Value))
                $child.Probability = 1
                $trigger.Afflictions.Add($child)
            }
        }
    }
    $state = New-Fixture ([Barotrauma.Affliction])
    Set-FixtureField $state Prefab $prefab
    Set-FixtureField $state _strength $strength
    Set-FixtureField $state activeEffectDirty $true
    $health = New-Fixture ([Barotrauma.CharacterHealth])
    [void]$extractor.GetMethod('Clear').Invoke($null, @())
    $result = $extractor.GetMethod('Build').Invoke($null, @($health, $state, $expanded))
    $render.Invoke($null, @($result, $expanded)) -replace '‖[^‖]+‖',''
}

function Assert-Text($actual, $expected) {
    if (!$actual.Contains($expected)) { throw "Expected '$expected' in '$actual'" }
}

$genes = Read-AfflictionFile 'AfflictionsGeneticMaterial.xml'
function Get-Gene($id) { $genes.Root.Elements() | Where-Object { $_.Attribute('identifier').Value -eq $id } }
Assert-Text (Get-HealthText (Get-Gene damageresistance) 96 $false) '+24.4% (+10% ~ +25%)'
Assert-Text (Get-HealthText (Get-Gene increasedswimmingspeed) 96 $false) '+48.4% (+10% ~ +50%)'
Assert-Text (Get-HealthText (Get-Gene naturalmeleeweapon) 96 $true) 'damage (Head)'
$gene = Get-Gene vigorondamage
$single = Get-HealthText $gene 72 $false
Assert-Text $single 'strengthen +45'
Assert-Text $single 'requires damage'
if ($single.Contains('+60')) { throw 'Inactive stage shown' }
$all = Get-HealthText $gene 72 $true
Assert-Text $all '60 ~ 80 (current)'
if ([regex]::Matches($all,'OnDamaged').Count -ne 5) { throw 'Expected five stages' }
foreach ($n in 20,40,60,80) {
    Assert-Text (Get-HealthText $gene $n $true) "$n (current)"
}

$base = Read-AfflictionFile 'Afflictions.xml'
$radiation = $base.Root.Elements() | Where-Object { $_.Attribute('identifier').Value -eq 'radiationsickness' }
$text = Get-HealthText $radiation 96 $true
Assert-Text $text '175 ~ 200'
if ([regex]::Matches($text,' ~ \d+ (?:\(current\) )?--').Count -ne 8 -or $text.Contains('disabledeltatime')) {
    throw "Invalid radiation stages: $text"
}

$sample = [System.Xml.Linq.XElement]::Parse(@'
<Affliction>
  <Effect minstrength="0" maxstrength="100">
    <AbilityFlag flagtype="ImmuneToPressure"/>
    <StatValue stattype="MedicalSkillBonus" value="15"/>
    <StatValue stattype="ExperienceGainMultiplier" value="0.2"/>
  </Effect>
  <PeriodicEffect mininterval="5" maxinterval="5" minstrength="50" maxstrength="100">
    <StatusEffect target="Character" setvalue="true" SpeedMultiplier="0.6"/>
  </PeriodicEffect>
</Affliction>
'@)
$text = Get-HealthText $sample 80 $false
foreach ($part in 'ImmuneToPressure', '+15', '+20%', '5s', 'x0.6') { Assert-Text $text $part }
if ((Get-HealthText $sample 40 $false).Contains('5s')) { throw 'Inactive periodic effect shown' }
$empty = [System.Xml.Linq.XElement]::Parse('<Affliction><Effect minstrength="0" maxstrength="100"/></Affliction>')
if (Get-HealthText $empty 25 $true) { throw 'Empty tooltip header' }
$formatter = $plugin.GetType('ItemInsight.Data.ValueFormatter').GetMethod('SignedAmount')
Assert-Text ($formatter.Invoke($null, @([single]-0.0025))) '-0.0025'
Write-Host 'Health tooltip offline checks passed.'
