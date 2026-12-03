# R20 测试证据汇总脚本
# 从 evidence/R20/test-results/*.run.json 出发，读取同名 .xml 的 <test-run>
# 属性，自动生成 TestSummary.md 的 BEGIN:GENERATED 区块。禁止手写数字。
#
# 用法：
#   powershell -ExecutionPolicy Bypass -File Tools/Summarize-TestEvidence.ps1 `
#       [-RepoRoot <仓库根目录>] [-OutFile <输出md路径>]
# 默认 RepoRoot 为脚本上一级目录（即仓库根）；默认 OutFile 为
# <RepoRoot>/evidence/R20/TestSummary.md。
# 对仓库只读，唯一写入是 OutFile 的 BEGIN/END:GENERATED 区块。
#
# 区块分三类：
#   1. 正式证据   —— 当前结论唯一依据（final-* 批次）
#   2. 已被取代   —— 保留运行痕迹与原始数字，不参与结论
#   3. 诊断运行   —— diag-* 探针失败，不参与结论
# 取代关系是显式白名单，不做时间猜测；新增批次时改 $supersededTags 即可。

[CmdletBinding()]
param(
    [string]$RepoRoot,
    [string]$OutFile
)

$ErrorActionPreference = 'Stop'

# ---- 定位仓库与输出 -------------------------------------------------------
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $RepoRoot) { $RepoRoot = Split-Path -Parent $scriptDir }  # 脚本上一级
$RepoRoot = (Resolve-Path -LiteralPath $RepoRoot).Path

$resultsDir = Join-Path $RepoRoot 'evidence/R20/test-results'
if (-not $OutFile) { $OutFile = Join-Path $RepoRoot 'evidence/R20/TestSummary.md' }

if (-not (Test-Path -LiteralPath $resultsDir)) {
    throw "test-results 目录不存在: $resultsDir"
}

# ---- 取代关系（显式白名单） -----------------------------------------------
$supersededReason = [ordered]@{
    'authorized-editmode'     = '同程序集全量由 editmode-all / final-editmode 取代；exit=-1 为进程提前终止'
    'editmode-all'            = '由 final-editmode 取代（同过滤、更晚）'
    'playmode-all'            = '修复前全程序集快照，由各 final-* 定向运行取代'
    'playmode-authorized'     = '由 fix-authorized2 / final-authorized 取代'
    'fix-authorized'          = '由 fix-authorized2 取代'
    'fix-authorized2'         = '由 final-authorized 取代'
    'playmode-r19-physics'    = '由 final-r19-physics 取代'
    'playmode-r19-scene'      = '由 final-r19-scene 取代'
    'playmode-stage2'         = '由 final-stage2 取代'
    'check-r19-scene'         = '由 final-r19-scene 取代'
    'fix-r19-single'          = '由 final-r19-scene 取代'
    'r19-scene-after-hostfix' = '由 check-r19-scene / final-r19-scene 取代'
    'final-editmode'          = '由 v2-editmode 取代（修复后重跑）'
    'final-r19-physics'       = '由 v2-r19-physics 取代'
    'final-r19-scene'         = '由 v2-r19-scene 取代'
    'final-stage2'            = '由 v2-stage2 取代'
    'final-authorized'        = '由 v3-authorized 取代（输出归属裁决 A 落地后重跑，仍 4/4）'
    'final-demo-hub'          = '由 v3-demo-hub 取代'
    'fix-visibility'          = '调试中间批次，由 v3-demo-hub 取代'
    'fix-hold'                = '调试中间批次，由 v3-demo-hub 取代'
    'fix-hold2'               = '调试中间批次，由 v3-demo-hub 取代'
    'fix-hold3'               = '调试中间批次，由 v3-demo-hub 取代'
    'fix-hold4'               = '调试中间批次，由 v3-demo-hub 取代'
    'fix-preempt'             = '调试中间批次，由 v3-demo-hub 取代'
    # R20 输出归属裁决 A 落地后重跑；v3-* 为当前正式批次。
    'v2-authorized'           = '由 v3-authorized 取代（裁决 A 落地后重跑，仍 4/4）'
    'v2-r19-scene'            = '由 v3-r19-scene 取代（裁决 A 落地后重跑，仍 2/2）'
    'v2-stage2'               = '由 v3-stage2 取代（裁决 A 落地后重跑，仍 11/12，失败项未变）'
    'v2-demo-hub'             = '由 v3-demo-hub 取代（裁决 A 落地后 6/6 全绿）'
}
$supersededTags = @($supersededReason.Keys)

# ---- 读取一次测试运行 ------------------------------------------------------
function Read-Run {
    param([string]$RunJsonPath)

    $run = Get-Content -LiteralPath $RunJsonPath -Raw | ConvertFrom-Json
    $tag = [string]$run.tag
    if (-not $tag) { $tag = [IO.Path]::GetFileNameWithoutExtension($RunJsonPath) }

    $rec = [ordered]@{
        Tag        = $tag
        Platform   = [string]$run.platform
        Filter     = [string]$run.assembly
        Total      = $null; Passed = $null; Failed = $null
        Inconcl    = $null; Skipped = $null
        Result     = ''; Exit = $null
        Finished   = [string]$run.finishedLocal
        Failures   = @()
        XmlExists  = $false
    }
    if ($run.filter) { $rec.Filter = "$($run.assembly) / $($run.filter)" }

    # 不能用 ChangeExtension（只替换最后一段）：x.run.json → 必须精确剥掉 .run.json
    $xmlPath = [regex]::Replace($RunJsonPath, '\.run\.json$', '.xml')
    if (Test-Path -LiteralPath $xmlPath) {
        $rec.XmlExists = $true
        [xml]$doc = Get-Content -LiteralPath $xmlPath -Raw
        $tr = $doc.SelectSingleNode('/test-run')
        if ($tr) {
            $rec.Total   = [int]$tr.total
            $rec.Passed  = [int]$tr.passed
            $rec.Failed  = [int]$tr.failed
            $rec.Inconcl = [int]$tr.inconclusive
            $rec.Skipped = [int]$tr.skipped
            $rec.Result  = [string]$tr.result
        }
        # 失败明细：test-case result 以 Failed 开头（含 Failed(Child)）
        $fails = $doc.SelectNodes("//test-case[starts-with(@result,'Failed')]")
        foreach ($f in $fails) {
            $msg = ''
            $m = $f.SelectSingleNode('failure/message')
            if ($m) {
                $msg = $m.InnerText.Trim()
                $nl = $msg.IndexOfAny([char[]]@("`r", "`n"))
                if ($nl -ge 0) { $msg = $msg.Substring(0, $nl) }
                if ($msg.Length -gt 160) { $msg = $msg.Substring(0, 160) }
            }
            $rec.Failures += [pscustomobject]@{
                Tag = $rec.Tag; Fullname = [string]$f.fullname; Message = $msg
            }
        }
    }
    if ($run.exitCode -ne $null) { $rec.Exit = [int]$run.exitCode }
    return [pscustomobject]$rec
}

# ---- 扫描全部 run.json -----------------------------------------------------
$runs = Get-ChildItem -LiteralPath $resultsDir -Filter '*.run.json' -File |
    Sort-Object Name | ForEach-Object { Read-Run -RunJsonPath $_.FullName }

$official   = @($runs | Where-Object { $_.Tag -notmatch '^diag-' -and $supersededTags -notcontains $_.Tag })
$superseded = @($runs | Where-Object { $_.Tag -notmatch '^diag-' -and $supersededTags -contains $_.Tag })
$diag       = @($runs | Where-Object { $_.Tag -match '^diag-' })

function VerdictOf($r) {
    if (-not $r.XmlExists -or $null -eq $r.Total) { return 'MISSING' }
    if ($r.Failed -eq 0 -and $r.Result -eq 'Passed' -and $r.Exit -eq 0) { return 'PASS' }
    return 'FAIL'
}

# ---- 生成 markdown 区块 ----------------------------------------------------
$sb = [System.Text.StringBuilder]::new()
[void]$sb.AppendLine("### 正式证据（当前结论唯一依据）")
[void]$sb.AppendLine()
[void]$sb.AppendLine('| Tag | Platform | Suite/Filter | Total | Passed | Failed | Exit | Finished | Verdict |')
[void]$sb.AppendLine('| --- | --- | --- | ---: | ---: | ---: | ---: | --- | --- |')
foreach ($r in ($official | Sort-Object Tag)) {
    $v = VerdictOf $r
    $fin = $r.Finished
    [void]$sb.AppendLine("| $($r.Tag) | $($r.Platform) | $($r.Filter) | $($r.Total) | $($r.Passed) | $($r.Failed) | $($r.Exit) | $fin | $v |")
}
[void]$sb.AppendLine()
[void]$sb.AppendLine("### 正式证据的失败明细")
[void]$sb.AppendLine()
$anyFail = $false
foreach ($r in ($official | Sort-Object Tag)) {
    foreach ($f in $r.Failures) {
        $anyFail = $true
        $one = ($f.Message -replace '\|', '\|')
        [void]$sb.AppendLine("- **$($f.Tag)** — ``$($f.Fullname)``")
        [void]$sb.AppendLine("  - $($one)")
    }
}
if (-not $anyFail) { [void]$sb.AppendLine('（正式证据无失败用例）') }

[void]$sb.AppendLine()
[void]$sb.AppendLine('### 已被取代的运行（保留原始数字，不参与结论）')
[void]$sb.AppendLine()
[void]$sb.AppendLine('| Tag | Total | Passed | Failed | Finished | 取代关系 |')
[void]$sb.AppendLine('| --- | ---: | ---: | ---: | --- | --- |')
foreach ($t in $supersededTags) {
    $r = $superseded | Where-Object { $_.Tag -eq $t } | Select-Object -First 1
    if (-not $r) { continue }
    [void]$sb.AppendLine("| $($r.Tag) | $($r.Total) | $($r.Passed) | $($r.Failed) | $($r.Finished) | $($supersededReason[$t]) |")
}
if (-not $superseded) { [void]$sb.AppendLine('（无被取代运行）') }

[void]$sb.AppendLine()
[void]$sb.AppendLine('### 诊断运行（探针，不计入结论）')
[void]$sb.AppendLine()
[void]$sb.AppendLine('| Tag | Total | Failed | Finished |')
[void]$sb.AppendLine('| --- | ---: | ---: | --- |')
foreach ($r in ($diag | Sort-Object Tag)) {
    [void]$sb.AppendLine("| $($r.Tag) | $($r.Total) | $($r.Failed) | $($r.Finished) |")
}
if (-not $diag) { [void]$sb.AppendLine('（无 diag- 运行）') }

# trace 校验小节（存在 summary.json 才读，不存在写占位）
$traceSummary = Join-Path $RepoRoot 'evidence/R20/trace-verify/summary.json'
[void]$sb.AppendLine()
[void]$sb.AppendLine("### Stage 2 trace 校验")
[void]$sb.AppendLine()
if (Test-Path -LiteralPath $traceSummary) {
    $tj = Get-Content -LiteralPath $traceSummary -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($null -ne $tj.scenes) {
        [void]$sb.AppendLine("场景总数：$($tj.scenes)；本次校验通过：$($tj.passed)。（来源：``evidence/R20/trace-verify/summary.json``）")
    }
    if ($tj.abortedOnFirstFailure) {
        [void]$sb.AppendLine()
        [void]$sb.AppendLine("校验器遇首个违约即中止（exit=$($tj.exitCode)），首个违约场景 ``$($tj.scenario)``：")
        [void]$sb.AppendLine()
        [void]$sb.AppendLine("> $($tj.firstFailure)")
        [void]$sb.AppendLine()
        $known = if ($tj.knownPreExisting) { '是（该缺陷已在干净基线复现，不属本分支引入）' } else { '否' }
        [void]$sb.AppendLine("中止后未检查的场景**没有**通过证明，不得写成「全部场景通过」。已知历史既有：$known。")
    }
} else {
    [void]$sb.AppendLine('（`evidence/R20/trace-verify/summary.json` 尚不存在）')
}
$generated = $sb.ToString().TrimEnd()

# ---- 写入 BEGIN/END 区块 --------------------------------------------------
$begin = '<!-- BEGIN:GENERATED -->'
$end   = '<!-- END:GENERATED -->'

if (Test-Path -LiteralPath $OutFile) {
    # ReadAllText 自动检测 BOM，无 BOM 时按 UTF-8 —— 不会误读为系统代码页
    $content = [IO.File]::ReadAllText($OutFile)
    $content = $content.Replace([string][char]0xFEFF, '')  # 清掉中部残留 BOM 字符（string-string 重载）
    # 不能把前置换行纳入匹配：那会把 BEGIN 拼到上一行末尾
    $pattern = "(?s)$([regex]::Escape($begin)).*?$([regex]::Escape($end))"
    $block = "$begin`r`n$generated`r`n$end"
    if ($content -match $pattern) {
        $content = [regex]::Replace($content, $pattern, $block, 'IgnoreCase')
    } else {
        $content += "`r`n$block`r`n"
    }
    # 统一无 BOM UTF-8（与仓库其他 .md 一致）
    [IO.File]::WriteAllText($OutFile, $content, [Text.UTF8Encoding]::new($false))
} else {
    $skel = @"
# R20 测试证据汇总

## 一句话结论

（见下方生成区块；未绿项说明与复现命令见后文。）

$begin
$generated
$end

## 未绿项逐条说明

（生成表格中每个 FAIL 的归因与根因见此处。）

## 复现命令

``````
powershell -ExecutionPolicy Bypass -File Tools/Run-UnityTests.ps1 -Platform <EditMode|PlayMode> -Assembly <程序集> -Filter <测试过滤> -Tag <标签>
``````
``````
powershell -ExecutionPolicy Bypass -File evidence/R19-stage2/verify_stage2_traces.ps1
``````

## 证据完整性声明

- 每个数字都可追到 ``evidence/R20/test-results/<tag>.xml``（脚本 ``Tools/Summarize-TestEvidence.ps1`` 自动解析生成）。
- ``<tag>.log`` 保存完整 Unity 输出；``<tag>.run.json`` 保存可复跑参数与退出码。
"@
    [IO.File]::WriteAllText($OutFile, $skel, [Text.UTF8Encoding]::new($false))
}

Write-Host "TestSummary 区块已写入: $OutFile（正式 $($official.Count) 项 / 取代 $($superseded.Count) 项 / 诊断 $($diag.Count) 项）"
