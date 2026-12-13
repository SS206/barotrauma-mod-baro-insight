param(
    [string]$GameDir = "",
    [string]$Configuration = "Release",
    [switch]$DeployToLocalMods
)

$ErrorActionPreference = "Stop"

$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$slnPath = Join-Path $scriptRoot "ItemInsight.sln"
$packageDir = Join-Path $scriptRoot "Package"

if ([string]::IsNullOrWhiteSpace($GameDir)) {
    if (-not [string]::IsNullOrWhiteSpace($env:BAROTRAUMA_DIR)) {
        $GameDir = $env:BAROTRAUMA_DIR
    }
    else {
        $programFilesX86 = ${env:ProgramFiles(x86)}
        if ([string]::IsNullOrWhiteSpace($programFilesX86)) {
            $programFilesX86 = $env:ProgramFiles
        }
        $GameDir = Join-Path $programFilesX86 "Steam\steamapps\common\Barotrauma"
    }
}

Write-Host "[ItemInsight] Building solution ($Configuration) with GameDir=$GameDir"
& dotnet build $slnPath -c $Configuration "-p:GameDir=$GameDir"
if ($LASTEXITCODE -ne 0) {
    throw "dotnet build failed with exit code $LASTEXITCODE"
}

$expectedFiles = @(
    (Join-Path $packageDir "filelist.xml"),
    (Join-Path $packageDir "PluginInfo.xml"),
    (Join-Path $packageDir "Texts\iteminfo.en.xml"),
    (Join-Path $packageDir "Texts\iteminfo.zh.xml"),
    (Join-Path $packageDir "bin\Client\ItemInsightClient.dll")
)

foreach ($file in $expectedFiles) {
    if (-not (Test-Path -LiteralPath $file)) {
        throw "Expected package file missing: $file"
    }
}

# 纯客户端守门：filelist.xml 一旦混入 Item/Character 等普通内容类型，整包就会变成需要与服务器同步的模组。
$filelist = [xml](Get-Content -LiteralPath (Join-Path $packageDir "filelist.xml") -Raw -Encoding UTF8)
$requiredEntries = @(
    "PluginInfo|%ModDir%/PluginInfo.xml",
    "Text|%ModDir%/Texts/iteminfo.en.xml",
    "Text|%ModDir%/Texts/iteminfo.zh.xml"
)
$entries = @($filelist.contentpackage.ChildNodes | Where-Object { $_.NodeType -eq "Element" } | ForEach-Object {
    "$($_.LocalName)|$($_.GetAttribute('file'))"
})
if ($entries.Count -ne $requiredEntries.Count -or (Compare-Object $requiredEntries $entries -CaseSensitive)) {
    throw "filelist.xml must reference PluginInfo.xml and both text files exactly once."
}
Write-Host "[ItemInsight] filelist.xml entries verified"

$pluginInfo = [xml](Get-Content -LiteralPath (Join-Path $packageDir "PluginInfo.xml") -Raw -Encoding UTF8)
if ($pluginInfo.PluginInfo.notsyncedinmultiplayer -ne "true") {
    throw 'PluginInfo.xml must declare notsyncedinmultiplayer="true".'
}
$assemblyInfos = @($pluginInfo.SelectNodes("/PluginInfo/MainAssemblyInfo"))
if ($assemblyInfos.Count -ne 1 -or $assemblyInfos[0].targets -ne "Client" -or
    $assemblyInfos[0].assemblypath -cne "%ModDir%/bin/Client/ItemInsightClient.dll") {
    throw "PluginInfo.xml must target Client with exactly one assembly at %ModDir%/bin/Client/ItemInsightClient.dll."
}
Write-Host "[ItemInsight] PluginInfo.xml verified: client-only, not synced in multiplayer"

$serverDir = Join-Path $packageDir "bin\Server"
if (Test-Path -LiteralPath $serverDir) {
    throw "Unexpected Server directory found in client-only package: $serverDir"
}

$dllPath = Join-Path $packageDir "bin\Client\ItemInsightClient.dll"
$dllBytes = [System.IO.File]::ReadAllBytes($dllPath)
$dllText = [System.Text.Encoding]::UTF8.GetString($dllBytes)
foreach ($marker in @("BaroMods", "GameVersion")) {
    if (-not $dllText.Contains($marker)) {
        throw "Assembly metadata '$marker' missing from $dllPath"
    }
}
Write-Host "[ItemInsight] Assembly metadata verified"

# 代码里所有查表都走 "iteminfo." 前缀，标签少写前缀会导致界面直接显示成标识符本身。
$textDir = Join-Path $packageDir "Texts"
$tagSets = @{}
foreach ($textFile in @("iteminfo.en.xml", "iteminfo.zh.xml")) {
    $path = Join-Path $textDir $textFile
    [xml]$doc = Get-Content -LiteralPath $path -Raw -Encoding UTF8
    $names = @($doc.infotexts.ChildNodes | Where-Object { $_.NodeType -eq "Element" } | ForEach-Object { $_.LocalName })
    $unprefixed = @($names | Where-Object { -not $_.StartsWith("iteminfo.") })
    if ($unprefixed.Count -gt 0) {
        throw "$textFile has tags without the 'iteminfo.' prefix: $($unprefixed -join ', ')"
    }

    # 这几项已被移出界面，残留在文本里通常意味着代码又把它捡回来了。
    $retired = @($names | Where-Object { $_ -match '^iteminfo\.field\.(capacity|indication|treatment|buff|harm)$' })
    if ($retired.Count -gt 0) {
        throw "$textFile still declares retired tags: $($retired -join ', ')"
    }

    $tagSets[$textFile] = $names
}
$onlyEn = @($tagSets["iteminfo.en.xml"] | Where-Object { $tagSets["iteminfo.zh.xml"] -notcontains $_ })
$onlyZh = @($tagSets["iteminfo.zh.xml"] | Where-Object { $tagSets["iteminfo.en.xml"] -notcontains $_ })
if ($onlyEn.Count -gt 0 -or $onlyZh.Count -gt 0) {
    throw "Text tag sets differ. Only in en: $($onlyEn -join ', ') / Only in zh: $($onlyZh -join ', ')"
}

$healthKeys = @("setting.health", "setting.health.tooltip", "health.effects", "health.current",
    "health.stages", "health.periodic", "health.resistance", "health.ondamaged", "health.immunetopressure")
foreach ($key in $healthKeys) {
    if ($tagSets["iteminfo.en.xml"] -notcontains "iteminfo.$key") { throw "Missing health label: $key" }
}

foreach ($reader in @("RuntimeItemReader", "TsmAttachmentProvider")) {
    $source = Get-Content -LiteralPath (Join-Path $scriptRoot "SharedSource\Data\$reader.cs") -Encoding UTF8 -Raw
    foreach ($label in [regex]::Matches($source, '"(runtime\.[a-z0-9]+)"')) {
        $key = "iteminfo." + $label.Groups[1].Value
        if ($tagSets["iteminfo.en.xml"] -notcontains $key) { throw "Missing runtime label: $key" }
    }
}

# 游戏里 damage 是创伤「类型」而不是某个原型，没有这个覆盖就会漏出裸 identifier。
if ($tagSets["iteminfo.zh.xml"] -notcontains "iteminfo.affliction.damage") {
    throw "iteminfo.affliction.damage is required to render the 'damage' affliction type in Chinese."
}

# 提示里的数值符号统一用 ASCII，全角括号/箭头/省略号在不同字体下宽度不一，会破坏对齐。
# 只检查会被直接拼进数值区域的标签；设置说明这类自然语言句子不受此限。
foreach ($textFile in @("iteminfo.en.xml", "iteminfo.zh.xml")) {
    [xml]$doc = Get-Content -LiteralPath (Join-Path $textDir $textFile) -Raw -Encoding UTF8
    $separator = $doc.SelectSingleNode("//iteminfo.separator")
    if ($separator -ne $null -and $separator.InnerText -match '[^\x00-\x7F]') {
        throw "$textFile/iteminfo.separator must be ASCII, found: $($separator.InnerText)"
    }
}
Write-Host "[ItemInsight] Numeric symbol tags verified: ASCII only"

# component.* 的兜底值是 XML 元素名本身，漏一个就会让中文界面冒出英文类名。
# 这里扫游戏物品目录里真实出现的组件元素名，逐个要求有标签；游戏目录不可用时跳过。
$itemsDir = Join-Path $GameDir "Content\Items"
if (Test-Path -LiteralPath $itemsDir) {
    # 这些元素不是 ItemComponent，不会进入模组信息段。
    $nonComponents = @(
        "sprite", "inventoryicon", "body", "price", "fabricate", "deconstruct",
        "preferredcontainer", "upgrade", "brokensprite", "decorativesprite",
        "containedsprite", "infectedsprite", "damagedinfectedsprite",
        "upgradepreviewsprite", "hidelinkedentity", "staticbody", "item",
        "itemcomponent", "clearall", "minimapicon", "skillrequirementhint",
        "suitabletreatment", "inheritconditionfromlinkedwall", "itemstats",
        "statuseffectonapproach", "aitarget", "swappableitem", "quality"
    )

    $used = @{}
    Get-ChildItem -LiteralPath $itemsDir -Recurse -Filter *.xml | ForEach-Object {
        try { [xml]$doc = Get-Content -LiteralPath $_.FullName -Raw -Encoding UTF8 } catch { return }
        foreach ($element in $doc.SelectNodes("//Item/*")) {
            $local = $element.LocalName.ToLowerInvariant()
            if ($nonComponents -contains $local) { continue }
            $used[$local] = $true
        }
    }

    $zhComponents = @($tagSets["iteminfo.zh.xml"] | Where-Object { $_ -match '^iteminfo\.component\.' })
    $untranslated = @()
    foreach ($name in $used.Keys) {
        if ($zhComponents -notcontains "iteminfo.component.$name") { $untranslated += $name }
    }
    if ($untranslated.Count -gt 0) {
        throw "$($untranslated.Count) component(s) have no iteminfo.component.* tag and would show a raw element name: $($untranslated -join ', ')"
    }
    Write-Host "[ItemInsight] Component tags verified: all $($used.Count) component elements translated"
} else {
    Write-Host "[ItemInsight] Component tags skipped: game content not found at $itemsDir"
}

# 层级分隔符必须与行内并列的 " | " 不同，否则玩家无法从字符上区分这两种语义。
$nestMatch = Select-String -LiteralPath (Join-Path $PSScriptRoot "SharedSource\Data\ValueFormatter.cs") `
    -Pattern 'NestSeparator\s*=\s*"([^"]*)"'
if ($nestMatch -and $nestMatch.Matches[0].Groups[1].Value -eq " | ") {
    throw "NestSeparator must differ from the inline ' | ' separator used by ComponentExtractor."
}

# 精神创伤脚本表的标签必须两边都在，否则界面会直接显示成 "nt.req.xxx" 这样的标识符。
$profilePath = Join-Path $PSScriptRoot "SharedSource\Data\NeurotraumaProfile.cs"
$profileCode = Get-Content -LiteralPath $profilePath -Raw -Encoding UTF8
$profileTags = @([regex]::Matches($profileCode, '"(nt\.[a-z0-9_.]+)"') | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique)
$missingProfileTags = @()
foreach ($tag in $profileTags) {
    $full = "iteminfo.$tag"
    if ($tagSets["iteminfo.en.xml"] -notcontains $full -or $tagSets["iteminfo.zh.xml"] -notcontains $full) {
        $missingProfileTags += $tag
    }
}
if ($missingProfileTags.Count -gt 0) {
    throw "$($missingProfileTags.Count) Neurotrauma script tag(s) have no text entry: $($missingProfileTags -join ', ')"
}
Write-Host "[ItemInsight] Neurotrauma script tags verified: $($profileTags.Count) tags present in both languages"

# 效果表按 identifier 硬编码，拼错不会有任何运行时反馈。
# 校验依据是该模组自己的内容 XML：表中的每个 identifier 都必须真的存在于精神创伤包里。
# 插件不在构建期依赖第三方 DLL 的字符串布局，因此这里只扫 XML，模组未安装时跳过此项。
$tableIds = @([regex]::Matches($profileCode, 't\["([a-z0-9_]+)"\]') | ForEach-Object { $_.Groups[1].Value } | Select-Object -Unique)
$workshopRoot = Join-Path $GameDir "..\..\workshop\content\602960"
$ntXmlIds = New-Object System.Collections.Generic.HashSet[string]
if (Test-Path -LiteralPath $workshopRoot) {
    $ntPackages = Get-ChildItem -LiteralPath $workshopRoot -Directory | Where-Object {
        $modConfig = Join-Path $_.FullName "ModConfig.xml"
        (Test-Path -LiteralPath $modConfig) -and
        ((Get-Content -LiteralPath $modConfig -Raw -Encoding UTF8) -match 'Neurotrauma')
    }
    foreach ($package in $ntPackages) {
        $xmlRoot = Join-Path $package.FullName "XML"
        if (-not (Test-Path -LiteralPath $xmlRoot)) { continue }
        Get-ChildItem -LiteralPath $xmlRoot -Recurse -Filter *.xml -File | ForEach-Object {
            try { [xml]$doc = Get-Content -LiteralPath $_.FullName -Raw -Encoding UTF8 } catch { return }
            foreach ($element in $doc.SelectNodes("//Items/Item")) {
                $id = $element.GetAttribute("identifier")
                if ($id) { [void]$ntXmlIds.Add($id) }
            }
        }
    }
}

if ($ntXmlIds.Count -gt 0) {
    $unknownIds = @($tableIds | Where-Object { -not $ntXmlIds.Contains($_) })
    if ($unknownIds.Count -gt 0) {
        throw "$($unknownIds.Count) identifier(s) in the Neurotrauma effect table do not exist in that mod: $($unknownIds -join ', ')"
    }
    Write-Host "[ItemInsight] Neurotrauma effect table verified: $($tableIds.Count) identifiers all present in the mod's XML"
} else {
    Write-Host "[ItemInsight] Neurotrauma effect table skipped: Neurotrauma package not found under $workshopRoot"
}

Write-Host "[ItemInsight] Text tags verified: $($tagSets['iteminfo.en.xml'].Count) prefixed tags, both files consistent"

Write-Host "[ItemInsight] Package verified at $packageDir"

if ($DeployToLocalMods) {
    $targetDir = Join-Path $GameDir "LocalMods\ItemInsight"
    if (-not (Test-Path -LiteralPath $targetDir)) {
        New-Item -ItemType Directory -Path $targetDir -Force | Out-Null
    }
    Copy-Item -Path (Join-Path $packageDir "*") -Destination $targetDir -Recurse -Force
    Write-Host "[ItemInsight] Deployed to $targetDir"
}
