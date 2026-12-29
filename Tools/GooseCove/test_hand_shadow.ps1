#requires -Version 7.4
Set-StrictMode -Version Latest
. "$PSScriptRoot/hand_shadow.ps1"

# All input is an in-memory fixture, never saved as an A recording.
function New-CupFrames {
    foreach ($i in 0..22) {
        $phase = if (!$i) { 'start' } elseif ($i -lt 9) { 'hold' } elseif ($i -eq 9) { 'release' } else { 'rest' }
        $pose = if ($i -lt 5) { -.228, 0, .064 }
                elseif ($i -eq 5) { -.228, .120, .064 }
                elseif ($i -eq 6) { .166, .120, -.061 }
                else { .166, .012, -.061 }
        @{
            source='A'; version='1.0'; kind='grasp'; clock='UnityRealtime'; sourceUnit='s'
            input='SyntheticDesktop'; hand='right'; objectId=601; frameId='table-m'
            runId='fixture'; session='one'; holdId='one-1'; epoch=2; sourceEpoch=9; generation=3
            seq=($i+1); sourceSeq=($i+11); physicsStep=($i+21); phase=$phase
            sourceTime=(1+$i*.02); receivedTime=(1.005+$i*.02)
            tracked=$true; supported=($i -lt 9); explicitOpen=($i -ge 9)
            supportMask=if ($i -lt 9) { 3 } else { 0 }
            confirmedContact=($i -lt 9); bottomSupported=($i -gt 9); pose=($pose + @(0,0,0,1))
        }
    }
}

function Test-CupCase([string]$Name, [scriptblock]$Change, [string]$Reason,
        [string]$Expected='unknown', [int]$Last=22, [bool]$Fixture=$true) {
    $rows = @(New-CupFrames)
    & $Change
    [string[]]$lines = $rows[0..$Last] | ForEach-Object { ConvertTo-Json -Compress -InputObject $_ }
    $report = [GooseCove.Breakfast.CupShadow]::Evaluate($lines, $Fixture) | ConvertFrom-Json
    if ($report.prediction -ne $Expected -or $report.reason -ne $Reason -or $report.fixture -ne $Fixture) {
        throw "$Name got $($report.prediction) $($report.reason)"
    }
    if ($Expected -eq 'success' -and ($report.actions -join ',') -ne
        'contact,stable,lift,enter,release,settling,rest,confirm,complete') {
        throw "$Name unexpected scoring sequence $($report.actions)"
    }
    [pscustomobject]@{case=$Name; fixture=$Fixture; prediction=$report.prediction; reason=$report.reason}
}

Test-CupCase placed {} placed success
Test-CupCase left { foreach ($r in $rows) { $r.hand='left' } } placed success
Test-CupCase same_fixture_without_opt_in {} unsupported_input -Fixture $false
Test-CupCase unmapped { foreach ($r in $rows) { $r.frameId='world-m' } } unmapped_pose
Test-CupCase unknown_source { $rows[0].input='mouse' } unknown_source
Test-CupCase stale { $rows[5].receivedTime=$rows[5].sourceTime+.045 } stale
Test-CupCase dropped { $rows[7].physicsStep++ } discontinuity
Test-CupCase duplicate { $rows[4].sourceSeq-- } discontinuity
Test-CupCase clock_gap { $rows[4].receivedTime+=.18; $rows[4].sourceTime+=.18 } discontinuity
Test-CupCase wrong_object { $rows[6].objectId=602 } invalid_identity
Test-CupCase old_session { $rows[9].session='other' } identity_changed
Test-CupCase wrong_hold { $rows[11].holdId='other' } identity_changed
Test-CupCase wrong_hand { $rows[7].hand='left' } identity_changed
Test-CupCase no_tracking { $rows[4].tracked=$false } tracking_lost
Test-CupCase no_contact { $rows[0].Remove('confirmedContact') } missing_contact
Test-CupCase lost_grip { $rows[6].supported=$false; $rows[6].supportMask=0 } hold_lost
Test-CupCase cancel { $rows[9].phase='cancel'; $rows[9].reason='binding_ended' } binding_ended
Test-CupCase no_release { $rows[9].phase='rest' } missing_release
Test-CupCase no_open { $rows[9].explicitOpen=$false } unconfirmed_release
Test-CupCase still_gripped { $rows[9].confirmedContact=$true } unconfirmed_release
Test-CupCase throw_twice { $rows[10].phase='release' } duplicate_release
Test-CupCase early {
    $rows[5].phase='release'; $rows[5].explicitOpen=$true; $rows[5].supported=$false; $rows[5].supportMask=0
    $rows[5].confirmedContact=$false
} early failed -Last 5
Test-CupCase outside { $rows[9].pose[0]=.265 } wrong_area failed
Test-CupCase collision { $rows[5].pose[1]=.016; $rows[6].pose[1]=.016 } collision failed
Test-CupCase tipped { $rows[8].pose[3]=.1 } invalid_pose
Test-CupCase no_bottom { $rows[15].Remove('bottomSupported') } unconfirmed_bottom
Test-CupCase no_support { $rows[13].bottomSupported=$false } unconfirmed_bottom
Test-CupCase no_rest {} rest_incomplete -Last 9
Test-CupCase too_short {} rest_incomplete -Last 21
Test-CupCase bounce { $rows[20].pose[1]=.020 } rest_incomplete
Test-CupCase drift { $rows[15].pose[0]=.169 } rest_incomplete
Test-CupCase malformed { $rows[2].Remove('supported') } invalid_row
