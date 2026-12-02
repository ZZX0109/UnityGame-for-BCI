param(
    [string]$TraceRoot = (Join-Path $PSScriptRoot "test-traces")
)

$ErrorActionPreference = "Stop"

function Fail([string]$Message) {
    throw "R19_STAGE2_TRACE_FAILURE: $Message"
}

function Read-Ndjson([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) {
        Fail "missing trace file $Path"
    }

    return @(Get-Content -LiteralPath $Path |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
        ForEach-Object { $_ | ConvertFrom-Json })
}

function Is-Finite([object]$Value) {
    if ($null -eq $Value) { return $false }
    $number = [double]$Value
    return -not [double]::IsNaN($number) -and
        -not [double]::IsInfinity($number)
}

function Vec3-Distance([object]$A, [object]$B) {
    $dx = [double]$A.x - [double]$B.x
    $dy = [double]$A.y - [double]$B.y
    $dz = [double]$A.z - [double]$B.z
    return [math]::Sqrt($dx * $dx + $dy * $dy + $dz * $dz)
}

function Array3-Distance([object]$A, [object]$B) {
    $dx = [double]$A[0] - [double]$B[0]
    $dy = [double]$A[1] - [double]$B[1]
    $dz = [double]$A[2] - [double]$B[2]
    return [math]::Sqrt($dx * $dx + $dy * $dy + $dz * $dz)
}

function Quaternion-Angle([object]$A, [object]$B) {
    $dot = [math]::Abs(
        [double]$A.x * [double]$B.x +
        [double]$A.y * [double]$B.y +
        [double]$A.z * [double]$B.z +
        [double]$A.w * [double]$B.w)
    $dot = [math]::Min(1.0, [math]::Max(0.0, $dot))
    return 2.0 * [math]::Acos($dot)
}

function Quaternion-ArrayAngle([object]$A, [object]$B) {
    $dot = [math]::Abs(
        [double]$A[0] * [double]$B[0] +
        [double]$A[1] * [double]$B[1] +
        [double]$A[2] * [double]$B[2] +
        [double]$A[3] * [double]$B[3])
    $dot = [math]::Min(1.0, [math]::Max(0.0, $dot))
    return 2.0 * [math]::Acos($dot)
}

$required = @(
    "SphereTranslation", "CylinderTranslation", "CylinderRotationX",
    "CylinderRotationY", "FingerTransferRegrasp",
    "TrackingLossRecovery", "WristDrivenNegativeControl",
    "SphereTranslationOutward", "SphereRotation", "BoxRotation",
    "FingerGaiting", "SlipDropRecovery",
    "PresetTrajectoryNegativeControl", "GraspModeSwitch"
)

$translationScenarios = @(
    "SphereTranslation", "CylinderTranslation", "SphereTranslationOutward"
)
$rotationScenarios = @(
    "CylinderRotationX", "CylinderRotationY", "SphereRotation", "BoxRotation"
)
$allTraces = @{}

foreach ($scenario in $required) {
    $baseName = Join-Path $TraceRoot "$scenario.acceptance"
    $mainRows = @(Read-Ndjson "$baseName.ndjson")
    $contactRows = @(Read-Ndjson "$baseName.contacts.ndjson")
    $executorRows = @(Read-Ndjson "$baseName.executor.ndjson")
    $palmRows = @(Read-Ndjson "$baseName.palm.ndjson")
    $allTraces[$scenario] = @{
        Main = $mainRows; Contacts = $contactRows
        Executor = $executorRows; Palm = $palmRows
    }

    if ($mainRows.Count -eq 0 -or $contactRows.Count -eq 0 -or
        $executorRows.Count -eq 0 -or $palmRows.Count -eq 0) {
        Fail "one or more aligned streams are empty for $scenario"
    }
    if (@($mainRows | Where-Object {
        $_.schema_version -ne "neuralife.r19-inhand/1.1.0" -or
        $_.source_type -ne "REPLAY" -or
        $_.physics_source -ne "UNITY_SIMULATION" -or
        $_.length_unit -ne "m" -or $_.angle_unit -ne "rad" -or
        $_.time_unit -ne "s" -or $_.direct_object_transform_write
    }).Count -ne 0) {
        Fail "schema/provenance/direct-write contract violated by $scenario"
    }

    $sampleIds = @($mainRows | ForEach-Object { $_.sample_id })
    if (@($sampleIds | Sort-Object -Unique).Count -ne $sampleIds.Count) {
        Fail "duplicate sample_id in $scenario"
    }
    for ($i = 1; $i -lt $mainRows.Count; $i++) {
        if ($mainRows[$i].fixed_step_index -le
                $mainRows[$i - 1].fixed_step_index -or
            $mainRows[$i].source_timestamp_s -lt
                $mainRows[$i - 1].source_timestamp_s) {
            Fail "non-monotonic time/order in $scenario at row $i"
        }
    }

    foreach ($row in $mainRows) {
        $finiteScalars = @(
            $row.source_timestamp_s, $row.fixed_time_s,
            $row.wrist_translation_from_reference_m,
            $row.wrist_rotation_from_reference_rad,
            $row.relative_displacement_norm_m, $row.relative_rotation_rad
        )
        if (@($finiteScalars | Where-Object { -not (Is-Finite $_) }).Count -ne 0) {
            Fail "non-finite main scalar in $scenario/$($row.sample_id)"
        }
        if ($row.validity -and -not [string]::IsNullOrEmpty($row.invalid_reason)) {
            Fail "valid main row carries invalid_reason in $scenario/$($row.sample_id)"
        }
        if (-not $row.validity -and
            [string]::IsNullOrEmpty($row.invalid_reason)) {
            Fail "invalid main row lacks invalid_reason in $scenario/$($row.sample_id)"
        }

        # Source-bearing rows join one-to-one to the accepted palm stream.
        # Tracking-loss rows deliberately use epoch/revision zero.
        if ($row.validity -and $row.source_epoch -gt 0) {
            $palmMatches = @($palmRows | Where-Object {
                $_.trajectory_id -eq $row.trajectory_id -and
                $_.hand -eq $row.hand -and
                $_.source_epoch -eq $row.source_epoch -and
                $_.source_revision -eq $row.source_revision -and
                [math]::Abs($_.hand_source_timestamp_s -
                    $row.source_timestamp_s) -le 1e-6
            })
            if ($palmMatches.Count -ne 1) {
                Fail "main/palm identity join is not one-to-one in $scenario/$($row.sample_id)"
            }
            $palm = $palmMatches[0]
            $mainPalmWorldPosition = @(
                $row.palm_world_position_m.x,
                $row.palm_world_position_m.y,
                $row.palm_world_position_m.z)
            $mainPalmWorldRotation = @(
                $row.palm_world_rotation_xyzw.x,
                $row.palm_world_rotation_xyzw.y,
                $row.palm_world_rotation_xyzw.z,
                $row.palm_world_rotation_xyzw.w)
            $palmWorldPositionError = Array3-Distance `
                $palm.palm_world_position_m $mainPalmWorldPosition
            $palmWorldRotationError = Quaternion-ArrayAngle `
                $palm.palm_world_rotation_xyzw $mainPalmWorldRotation
            if (-not $palm.validity -or
                $palmWorldPositionError -gt 1e-5 -or
                $palmWorldRotationError -gt 1e-3) {
                Fail "main/palm hand-pose join disagrees in $scenario/$($row.sample_id)"
            }

            $contactMatches = @($contactRows | Where-Object {
                $_.record_kind -eq "geometry" -and
                $_.scenario_id -eq $row.scenario_id -and
                $_.phase -eq $row.phase -and $_.hand -eq $row.hand -and
                $_.source_epoch -eq $row.source_epoch -and
                $_.revision -eq $row.source_revision -and
                [math]::Abs($_.source_timestamp -
                    $row.source_timestamp_s) -le 1e-6
            })
            if ($contactMatches.Count -eq 0) {
                Fail "main/contact geometry join missing in $scenario/$($row.sample_id)"
            }
        }

        # Executor rows have no scenario_id/sample_id. Join an accepted target
        # through its strongest composite identity instead of inventing a key.
        if ($row.target_update_accepted) {
            $executorMatches = @($executorRows | Where-Object {
                $_.event_type -eq "relative_target" -and $_.accepted -and
                $_.object_id -eq $row.object_id -and
                $_.hand -ieq $row.hand -and
                $_.source_epoch -eq $row.source_epoch -and
                $_.source_revision -eq $row.source_revision -and
                $_.command_sequence -eq $row.command_sequence -and
                $_.transition_sequence -eq $row.transition_sequence
            })
            if ($executorMatches.Count -ne 1) {
                Fail "main/executor target join is not one-to-one in $scenario/$($row.sample_id)"
            }
        }
    }

    if ($translationScenarios -contains $scenario -or
        $rotationScenarios -contains $scenario) {
        $counted = @($mainRows | Where-Object { $_.manipulation_counted })
        if ($counted.Count -eq 0) {
            Fail "no counted fixed-wrist active motion in $scenario"
        }
        if (@($counted | Where-Object {
            -not $_.validity -or -not $_.pose_validity -or
            -not $_.geometry_evaluated -or -not $_.geometry_validity -or
            -not $_.authorization_evaluated -or
            -not $_.authorization_validity -or
            $_.validity_scope -ne "POSE_RECORD_ONLY" -or
            $_.requested_finger_mask -ne $_.contact_eligibility_mask -or
            $_.requested_finger_mask -ne $_.active_finger_mask -or
            -not $_.target_update_accepted -or
            -not $_.wrist_within_bound -or -not $_.constraint_active -or
            -not $_.has_owner -or $_.owner_hand -ne "left" -or
            $_.active_binding_count -ne 1 -or
            $_.binding_joint_instance_id -eq 0 -or
            $_.wrist_translation_from_reference_m -gt 0.001 -or
            $_.wrist_rotation_from_reference_rad -gt
                ([math]::PI / 180.0) -or
            $_.finger_control_delta_l2 -lt 0.05
        }).Count -ne 0) {
            Fail "counted motion admission contract violated by $scenario"
        }
        foreach ($row in $counted) {
            $distances = @($row.active_surface_signed_distances_m)
            if ($distances.Count -lt 2 -or
                @($distances | Where-Object {
                    $_ -lt -0.16 -or $_ -gt 0.006
                }).Count -ne 0) {
                Fail "counted signed-distance bounds violated by $scenario/$($row.sample_id)"
            }
        }

        $first = $counted[0]
        $maxPositionChange = 0.0
        $maxRotationChange = 0.0
        foreach ($row in $counted) {
            $positionChange = Vec3-Distance `
                $first.actual_palm_relative_position_m `
                $row.actual_palm_relative_position_m
            $rotationChange = Quaternion-Angle `
                $first.actual_palm_relative_rotation_xyzw `
                $row.actual_palm_relative_rotation_xyzw
            $maxPositionChange = [math]::Max(
                $maxPositionChange, $positionChange)
            $maxRotationChange = [math]::Max(
                $maxRotationChange, $rotationChange)
        }
        if ($translationScenarios -contains $scenario -and
            $maxPositionChange -le 1e-4) {
            Fail "no independently observed non-trivial translation in $scenario"
        }
        if ($rotationScenarios -contains $scenario -and
            $maxRotationChange -le 1e-3) {
            Fail "no independently observed non-trivial rotation in $scenario"
        }
    }
}

$preset = @($allTraces["PresetTrajectoryNegativeControl"].Main)
$presetAccepted = @($preset | Where-Object { $_.target_update_accepted })
if ($presetAccepted.Count -eq 0 -or
    @($preset | Where-Object { $_.manipulation_counted }).Count -ne 0) {
    Fail "preset trajectory was not executed-and-excluded"
}
$presetPositionChange = Vec3-Distance `
    $presetAccepted[0].actual_palm_relative_position_m `
    $presetAccepted[-1].actual_palm_relative_position_m
$presetRotationChange = Quaternion-Angle `
    $presetAccepted[0].actual_palm_relative_rotation_xyzw `
    $presetAccepted[-1].actual_palm_relative_rotation_xyzw
if ($presetPositionChange -le 1e-4 -and $presetRotationChange -le 1e-3) {
    Fail "preset negative control did not produce independently observed motion"
}

$wrist = @($allTraces["WristDrivenNegativeControl"].Main)
if (@($wrist | Where-Object { $_.manipulation_counted }).Count -ne 0) {
    Fail "wrist-only negative control counted as active manipulation"
}

$slip = @($allTraces["SlipDropRecovery"].Main)
if (@($slip | Where-Object { $_.terminal -eq "SlipDropped" }).Count -ne 1 -or
    @($slip | Where-Object {
        $_.fault_injection -eq
            "RIGIDBODY_VELOCITY_CHANGE_AND_TEMP_SLIP_LIMIT" -and
        $_.impulse_velocity_delta_mps -gt 0 -and
        $_.pre_drop_position_error_m -gt $_.injected_slip_limit_m
    }).Count -eq 0) {
    Fail "slip/drop fault evidence is incomplete"
}
$slipDrops = @($allTraces["SlipDropRecovery"].Executor |
    Where-Object {
        $_.event_type -eq "physical_drop" -and -not $_.accepted -and
        $_.refusal -eq "SlipExceeded" -and $_.terminal -eq "SlipDropped"
    })
if ($slipDrops.Count -ne 1) {
    Fail "executor did not record exactly one SlipExceeded/SlipDropped"
}

$transfer = @($allTraces["FingerTransferRegrasp"].Main |
    Where-Object { $_.phase -in @(
        "little_overlap", "ring_to_little_transfer", "ring_regrasp") })
if (@($transfer | Where-Object {
    -not $_.constraint_active -or $_.active_binding_count -ne 1 -or
    -not [string]::IsNullOrEmpty($_.terminal)
}).Count -ne 0 -or
    @($transfer.binding_joint_instance_id | Where-Object { $_ -ne 0 } |
        Sort-Object -Unique).Count -ne 1) {
    Fail "transfer/regrasp did not preserve one live binding"
}

$modeMain = @($allTraces["GraspModeSwitch"].Main |
    Where-Object { $_.constraint_active })
if (@($modeMain | Where-Object {
        $_.phase -eq "mode_switch_acquire" -and
        $_.grasp_mode -eq "Pinch" -and $_.active_finger_mask -eq 3
    }).Count -eq 0 -or
    @($modeMain | Where-Object {
        $_.phase -eq "mode_power_reference" -and
        $_.grasp_mode -eq "Power" -and $_.active_finger_mask -eq 15
    }).Count -eq 0) {
    Fail "canonical grasp-mode switch missing Pinch or Power"
}
$modeTransitions = @($allTraces["GraspModeSwitch"].Contacts |
    Where-Object {
        $_.record_kind -eq "grasp_transition" -and
        $_.phase -in @("mode_switch_acquire", "mode_power_reference")
    })
$pinchIndex = -1
$powerIndex = -1
for ($i = 0; $i -lt $modeTransitions.Count; $i++) {
    if ($pinchIndex -lt 0 -and $modeTransitions[$i].grasp_mode -eq "Pinch") {
        $pinchIndex = $i
    }
    if ($powerIndex -lt 0 -and
        $modeTransitions[$i].grasp_mode -eq "Power" -and
        $modeTransitions[$i].grasp_transition -eq "GraspMaintained") {
        $powerIndex = $i
    }
}
if ($pinchIndex -lt 0 -or $powerIndex -le $pinchIndex) {
    Fail "contact stream lacks canonical Pinch-to-Power coordinator transition"
}

Write-Output ("STAGE2_TRACE_VERIFICATION_PASS scenarios={0}" -f
    $required.Count)
