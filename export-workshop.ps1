#Requires -Version 7.4
param([ValidateSet('zh','en','both')][string]$Language = 'both')
$ErrorActionPreference = 'Stop'
$page = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'docs/WORKSHOP.md') -Raw -Encoding utf8
$parts = [regex]::Split($page, '(?m)^## (?:简体中文|English)\r?$')
if ($parts.Count -ne 3 -or $page.IndexOf('## 简体中文') -gt $page.IndexOf('## English')) {
    throw 'Expected Chinese and English workshop sections in that order.'
}
foreach ($i in 1,2) {
    $lang = @('zh','en')[$i-1]
    if ($Language -notin @('both',$lang)) { continue }
    $body = $parts[$i].Trim()
    if ([regex]::Matches($body,'\[.+?\]\(https://github\.com/[^)]+\)').Count -ne 1) {
        throw "Expected one GitHub link in $lang."
    }
    $body = $body -replace '\*\*([^*]+)\*\*','[b]$1[/b]' -replace '\[([^\]]+)\]\((https://[^)]+)\)','[url=$2]$1[/url]'
    $body = $body -replace '(?m)(?:^- [^\r\n]+\r?\n)+', {
        "[list]`n" + ($_.Value -replace '(?m)^- ','[*]') + "[/list]`n"
    }
    $body
    if ($Language -eq 'both' -and $i -eq 1) { '' }
}
