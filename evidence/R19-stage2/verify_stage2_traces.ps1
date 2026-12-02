param(
    [string]$TraceRoot = (Join-Path $PSScriptRoot "test-traces")
)

$ErrorActionPreference = "Stop"

# Independent review limits. These are deliberately not read from the Unity
# scene or the runtime driver, so a relaxed producer configuration cannot make
# its own evidence pass.
$ReviewMinSignedDistanceM = -0.008
$ReviewMaxSignedDistanceM = 0.006
$ReviewSurfaceAgreementM = 0.003
$ReviewReconstructionToleranceM = 0.00001
$ReviewScalarToleranceM = 0.00002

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

function Vec3-Add([object]$A, [object]$B) {
    return [pscustomobject]@{
        x = [double]$A.x + [double]$B.x
        y = [double]$A.y + [double]$B.y
        z = [double]$A.z + [double]$B.z
    }
}

function Vec3-Dot([object]$A, [object]$B) {
    return [double]$A.x * [double]$B.x +
        [double]$A.y * [double]$B.y +
        [double]$A.z * [double]$B.z
}

function Vec3-Magnitude([object]$Value) {
    return [math]::Sqrt((Vec3-Dot $Value $Value))
}

function Quaternion-RotateVector([object]$Quaternion, [object]$Vector) {
    # Unit-quaternion vector rotation in expanded form:
    # v' = v + 2*w*(q.xyz x v) + 2*(q.xyz x (q.xyz x v)).
    $qx = [double]$Quaternion.x
    $qy = [double]$Quaternion.y
    $qz = [double]$Quaternion.z
    $qw = [double]$Quaternion.w
    $vx = [double]$Vector.x
    $vy = [double]$Vector.y
    $vz = [double]$Vector.z
    $tx = 2.0 * ($qy * $vz - $qz * $vy)
    $ty = 2.0 * ($qz * $vx - $qx * $vz)
    $tz = 2.0 * ($qx * $vy - $qy * $vx)
    return [pscustomobject]@{
        x = $vx + $qw * $tx + ($qy * $tz - $qz * $ty)
        y = $vy + $qw * $ty + ($qz * $tx - $qx * $tz)
        z = $vz + $qw * $tz + ($qx * $ty - $qy * $tx)
    }
}

function Count-SetBits([int]$Value) {
    $count = 0
    $remaining = $Value
    while ($remaining -ne 0) {
        $count += ($remaining -band 1)
        $remaining = $remaining -shr 1
    }
    return $count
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
    if (@($executorRows | Where-Object {
        $_.schema_version -ne "neuralife.physical_grasp.v1.1.0"
    }).Count -ne 0) {
        Fail "executor trace does not declare the Host-step commit schema in $scenario"
    }
    $commitRows = @($executorRows | Where-Object {
        $_.event_type -eq "relative_target_commit"
    })
    if (@($commitRows | Where-Object {
        -not $_.accepted -or $_.binding_generation -le 0 -or
        $_.host_physics_step -le 0 -or
        -not (Is-Finite $_.physics_step_dt_s) -or
        $_.physics_step_dt_s -le 0 -or $_.relative_target_pending -or
        $_.relative_target_commit_count -le 0
    }).Count -ne 0) {
        Fail "executor commit step/generation contract violated by $scenario"
    }
    $duplicateCommitSteps = @($commitRows | Group-Object {
        "{0}|{1}|{2}" -f $_.object_id, $_.binding_generation,
            $_.host_physics_step
    } | Where-Object { $_.Count -gt 1 })
    if ($duplicateCommitSteps.Count -ne 0) {
        Fail "more than one target commit occurred per object/generation/step in $scenario"
    }
    $lastCommitCount = @{}
    foreach ($commit in @($commitRows | Sort-Object record_sequence)) {
        $generationKey = "{0}|{1}" -f $commit.object_id,
            $commit.binding_generation
        if ($lastCommitCount.ContainsKey($generationKey) -and
            $commit.relative_target_commit_count -ne
                ($lastCommitCount[$generationKey] + 1)) {
            Fail "target commit count skipped or repeated in $scenario"
        }
        $lastCommitCount[$generationKey] =
            [long]$commit.relative_target_commit_count
    }
    if (@($mainRows | Where-Object {
        $_.schema_version -ne "neuralife.r19-inhand/1.2.0" -or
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

        # Executor rows have no scenario_id/sample_id. Join the single physical
        # commit (not a queued/replaced request) through its strongest composite
        # identity instead of inventing a key.
        if ($row.target_update_accepted) {
            if (-not $row.target_request_accepted -or
                $row.target_commit_count -ne 1 -or
                $row.target_commit_host_physics_step -le 0 -or
                $row.binding_generation -le 0) {
                Fail "main row claims a target update without one committed request in $scenario/$($row.sample_id)"
            }
            $executorMatches = @($executorRows | Where-Object {
                $_.event_type -eq "relative_target_commit" -and $_.accepted -and
                $_.object_id -eq $row.object_id -and
                $_.hand -ieq $row.hand -and
                $_.source_epoch -eq $row.source_epoch -and
                $_.source_revision -eq $row.source_revision -and
                $_.command_sequence -eq $row.command_sequence -and
                $_.transition_sequence -eq $row.transition_sequence -and
                $_.binding_generation -eq $row.binding_generation -and
                $_.host_physics_step -eq
                    $row.target_commit_host_physics_step
            })
            if ($executorMatches.Count -ne 1) {
                Fail "main/executor target join is not one-to-one in $scenario/$($row.sample_id)"
            }
            if ([bool]$executorMatches[0].relative_target_clamped -ne
                [bool]$row.target_clamped) {
                Fail "main/executor committed clamp disagrees in $scenario/$($row.sample_id)"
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
            -not $_.gravity_compensated -or
            -not $_.support_collision_ignored -or
            -not $_.has_owner -or $_.owner_hand -ne "left" -or
            $_.active_binding_count -ne 1 -or
            $_.binding_generation -le 0 -or
            $_.binding_joint_instance_id -eq 0 -or
            $_.wrist_translation_from_reference_m -gt 0.001 -or
            $_.wrist_rotation_from_reference_rad -gt
                ([math]::PI / 180.0) -or
            $_.finger_control_delta_l2 -lt 0.05
        }).Count -ne 0) {
            Fail "counted motion admission contract violated by $scenario"
        }
        foreach ($row in $counted) {
            $locals = @($row.active_tip_palm_local_positions_m)
            $tipBoneLocals = @(
                $row.active_tip_bone_palm_local_positions_m)
            $handWorld = @($row.active_hand_surface_world_positions_m)
            $analyticSurfaces = @(
                $row.active_analytic_surface_world_positions_m)
            $surfaceNormals = @($row.active_surface_normals_world)
            $colliderSurfaces = @(
                $row.active_collider_surface_world_positions_m)
            $analyticDistances = @($row.active_surface_signed_distances_m)
            $colliderDistances = @(
                $row.active_collider_signed_distances_m)
            $surfaceErrors = @(
                $row.active_analytic_collider_surface_errors_m)
            $geometryCount = $locals.Count
            $activeFingerCount = Count-SetBits `
                ([int]$row.active_finger_mask)
            if ($geometryCount -lt 2 -or
                $tipBoneLocals.Count -ne $activeFingerCount -or
                $handWorld.Count -ne $geometryCount -or
                $analyticSurfaces.Count -ne $geometryCount -or
                $surfaceNormals.Count -ne $geometryCount -or
                $colliderSurfaces.Count -ne $geometryCount -or
                $analyticDistances.Count -ne $geometryCount -or
                $colliderDistances.Count -ne $geometryCount -or
                $surfaceErrors.Count -ne $geometryCount) {
                Fail "counted geometry arrays are missing or misaligned in $scenario/$($row.sample_id)"
            }
            if (@($tipBoneLocals | Where-Object {
                -not (Is-Finite $_.x) -or -not (Is-Finite $_.y) -or
                -not (Is-Finite $_.z)
            }).Count -ne 0) {
                Fail "active Elena tip-bone palm-local data is non-finite in $scenario/$($row.sample_id)"
            }
            if (-not $row.collider_validation_evaluated -or
                -not $row.collider_validation_validity -or
                -not [string]::IsNullOrEmpty(
                    $row.collider_validation_reason)) {
                Fail "collider validation rejected counted row in $scenario/$($row.sample_id):$($row.collider_validation_reason)"
            }

            for ($geometryIndex = 0;
                 $geometryIndex -lt $geometryCount;
                 $geometryIndex++) {
                $normalMagnitude = Vec3-Magnitude $surfaceNormals[$geometryIndex]
                if (-not (Is-Finite $normalMagnitude) -or
                    [math]::Abs($normalMagnitude - 1.0) -gt 0.001) {
                    Fail "non-unit surface normal in $scenario/$($row.sample_id)/$geometryIndex"
                }

                $rotatedLocal = Quaternion-RotateVector `
                    $row.palm_world_rotation_xyzw $locals[$geometryIndex]
                $reconstructed = Vec3-Add `
                    $row.palm_world_position_m `
                    $rotatedLocal
                if ((Vec3-Distance $reconstructed `
                        $handWorld[$geometryIndex]) -gt
                    $ReviewReconstructionToleranceM) {
                    Fail "palm/local hand-point reconstruction disagrees in $scenario/$($row.sample_id)/$geometryIndex"
                }

                $analyticDistance = [double]$analyticDistances[$geometryIndex]
                $colliderDistance = [double]$colliderDistances[$geometryIndex]
                $surfaceError = [double]$surfaceErrors[$geometryIndex]
                if (-not (Is-Finite $analyticDistance) -or
                    -not (Is-Finite $colliderDistance) -or
                    -not (Is-Finite $surfaceError)) {
                    Fail "non-finite contact geometry in $scenario/$($row.sample_id)/$geometryIndex"
                }
                if ($analyticDistance -lt $ReviewMinSignedDistanceM -or
                    $analyticDistance -gt $ReviewMaxSignedDistanceM -or
                    $colliderDistance -lt $ReviewMinSignedDistanceM -or
                    $colliderDistance -gt $ReviewMaxSignedDistanceM) {
                    Fail "independent [-8,+6]mm contact band violated by $scenario/$($row.sample_id)/$geometryIndex"
                }

                $measuredSurfaceError = Vec3-Distance `
                    $analyticSurfaces[$geometryIndex] `
                    $colliderSurfaces[$geometryIndex]
                if ($surfaceError -gt $ReviewSurfaceAgreementM -or
                    $measuredSurfaceError -gt $ReviewSurfaceAgreementM -or
                    [math]::Abs($surfaceError - $measuredSurfaceError) -gt
                        $ReviewScalarToleranceM) {
                    Fail "analytic/collider surface disagreement in $scenario/$($row.sample_id)/$geometryIndex"
                }

                $analyticOffset = [pscustomobject]@{
                    x = [double]$handWorld[$geometryIndex].x -
                        [double]$analyticSurfaces[$geometryIndex].x
                    y = [double]$handWorld[$geometryIndex].y -
                        [double]$analyticSurfaces[$geometryIndex].y
                    z = [double]$handWorld[$geometryIndex].z -
                        [double]$analyticSurfaces[$geometryIndex].z
                }
                $colliderOffset = [pscustomobject]@{
                    x = [double]$handWorld[$geometryIndex].x -
                        [double]$colliderSurfaces[$geometryIndex].x
                    y = [double]$handWorld[$geometryIndex].y -
                        [double]$colliderSurfaces[$geometryIndex].y
                    z = [double]$handWorld[$geometryIndex].z -
                        [double]$colliderSurfaces[$geometryIndex].z
                }
                $recomputedAnalyticDistance = Vec3-Dot `
                    $analyticOffset $surfaceNormals[$geometryIndex]
                $recomputedColliderDistance = Vec3-Dot `
                    $colliderOffset $surfaceNormals[$geometryIndex]
                if ([math]::Abs($recomputedAnalyticDistance -
                        $analyticDistance) -gt $ReviewScalarToleranceM -or
                    [math]::Abs($recomputedColliderDistance -
                        $colliderDistance) -gt $ReviewScalarToleranceM -or
                    [math]::Abs($analyticDistance - $colliderDistance) -gt
                        $ReviewSurfaceAgreementM) {
                    Fail "exported signed distance cannot be recomputed in $scenario/$($row.sample_id)/$geometryIndex"
                }
            }
        }

        # Contact-valid counted rows prove command admission. Rigidbody outcome
        # is asynchronous, so independently measure the action and settle rows
        # against the exported immutable initial palm-relative pose.
        $outcomeRows = if ($translationScenarios -contains $scenario) {
            @($mainRows | Where-Object {
                $_.pose_validity -and
                ($_.phase -like "*finger_translation*" -or
                 $_.phase -like "*_settle")
            })
        } else {
            @($mainRows | Where-Object {
                $_.pose_validity -and
                ($_.phase -like "*finger_rotation*" -or
                 $_.phase -like "*_settle")
            })
        }
        if ($outcomeRows.Count -eq 0) {
            Fail "no time-aligned manipulation outcome rows in $scenario"
        }
        $maxPositionChange = 0.0
        $maxRotationChange = 0.0
        foreach ($row in $outcomeRows) {
            $positionChange = Vec3-Distance `
                $row.initial_palm_relative_position_m `
                $row.actual_palm_relative_position_m
            $rotationChange = Quaternion-Angle `
                $row.initial_palm_relative_rotation_xyzw `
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

$continuousTransferPhases = @(
    "little_overlap",
    "ring_to_little_transfer",
    "ring_regrasp",
    "thumb_release_to_other_fingers",
    "other_fingers_active_translation",
    "thumb_return_overlap",
    "other_fingers_release_to_thumb"
)
$transfer = @($allTraces["FingerTransferRegrasp"].Main |
    Where-Object { $_.phase -in $continuousTransferPhases })
$transferJoints = @($transfer.binding_joint_instance_id |
    Where-Object { $_ -ne 0 } | Sort-Object -Unique)
if ($transfer.Count -eq 0 -or
    @($transfer | Where-Object {
        -not $_.has_owner -or -not $_.constraint_active -or
        $_.active_binding_count -ne 1 -or
        -not [string]::IsNullOrEmpty($_.terminal)
    }).Count -ne 0 -or $transferJoints.Count -ne 1) {
    Fail "continuous transfer did not preserve one owner, Joint and binding"
}
$transferJoint = $transferJoints[0]
$transferInitialEpoch = ($transfer.source_epoch |
    Measure-Object -Maximum).Maximum

$transferMasks = [ordered]@{
    little_overlap = 31
    ring_to_little_transfer = 23
    ring_regrasp = 31
    thumb_release_to_other_fingers = 30
    other_fingers_active_translation = 30
    thumb_return_overlap = 31
    other_fingers_release_to_thumb = 3
}
foreach ($phaseName in $transferMasks.Keys) {
    $expectedMask = [int]$transferMasks[$phaseName]
    $phaseRows = @($transfer | Where-Object { $_.phase -eq $phaseName })
    if ($phaseRows.Count -eq 0 -or
        @($phaseRows | Where-Object {
            $_.requested_finger_mask -ne $expectedMask -or
            $_.contact_eligibility_mask -ne $expectedMask
        }).Count -ne 0 -or
        @($phaseRows | Where-Object {
            $_.active_finger_mask -eq $expectedMask
        }).Count -eq 0) {
        Fail "continuous transfer mask contract failed in $phaseName"
    }
}

$thumbRelease = @($transfer |
    Where-Object { $_.phase -eq "thumb_release_to_other_fingers" })
if (@($thumbRelease | Where-Object {
        $_.grasp_mode -eq "FingerCage" -and
        $_.active_finger_mask -eq 30
    }).Count -eq 0) {
    Fail "Thumb-open interval never reached the explicit FingerCage mode"
}
$thumbMaintained = @($allTraces["FingerTransferRegrasp"].Contacts |
    Where-Object {
        $_.record_kind -eq "grasp_transition" -and
        $_.phase -eq "thumb_release_to_other_fingers" -and
        $_.grasp_transition -eq "GraspMaintained" -and
        $_.grasp_mode -eq "FingerCage"
    })
$thumbReleased = @($allTraces["FingerTransferRegrasp"].Contacts |
    Where-Object {
        $_.record_kind -eq "grasp_transition" -and
        $_.phase -eq "thumb_release_to_other_fingers" -and
        $_.grasp_transition -eq "GraspReleased"
    })
if ($thumbMaintained.Count -ne 1 -or $thumbReleased.Count -ne 0) {
    Fail "coordinator did not maintain exactly one FingerCage transition"
}

$otherFingerPhase = @($transfer | Where-Object {
    $_.phase -eq "other_fingers_active_translation"
})
$otherFingerMotion = @($otherFingerPhase | Where-Object {
    $_.manipulation_counted -and $_.has_owner -and
    $_.constraint_active -and $_.active_binding_count -eq 1 -and
    $_.active_finger_mask -eq 30 -and
    $_.finger_control_delta_l2 -ge 0.05 -and
    $_.target_update_accepted -and
    $_.binding_joint_instance_id -eq $transferJoint
})
if ($otherFingerMotion.Count -eq 0) {
    Fail "non-Thumb fingers produced no admitted motion on the original binding"
}
$otherFingerStart = $otherFingerPhase[0].actual_palm_relative_position_m
$otherFingerTravel = 0.0
foreach ($row in $otherFingerPhase) {
    $distance = Vec3-Distance $otherFingerStart `
        $row.actual_palm_relative_position_m
    $otherFingerTravel = [math]::Max($otherFingerTravel, $distance)
}
if ($otherFingerTravel -le 0.0001) {
    Fail "Thumb-open phase has target requests but no realized Rigidbody motion"
}

$transferSeparation = @($allTraces["FingerTransferRegrasp"].Main |
    Where-Object {
        $_.phase -eq "thumb_transfer_fresh_epoch_separation"
    })
if ($transferSeparation.Count -eq 0 -or
    @($transferSeparation | Where-Object {
        $_.source_epoch -le $transferInitialEpoch -or $_.has_owner -or
        $_.constraint_active -or $_.active_binding_count -ne 0
    }).Count -ne 0) {
    Fail "Thumb transfer did not separate without ownership on a fresh epoch"
}
$thumbReacquirePhase = @($allTraces["FingerTransferRegrasp"].Main |
    Where-Object { $_.phase -eq "fresh_epoch_thumb_reacquire" })
$thumbAcquireTransitions = @(
    $allTraces["FingerTransferRegrasp"].Contacts | Where-Object {
        $_.record_kind -eq "grasp_transition" -and
        $_.phase -eq "fresh_epoch_thumb_reacquire" -and
        $_.grasp_transition -eq "GraspAcquired"
    })
if ($thumbReacquirePhase.Count -eq 0 -or
    @($thumbReacquirePhase | Where-Object {
        $_.source_epoch -le $transferInitialEpoch -or
        $_.requested_finger_mask -ne 3 -or
        ($_.contact_eligibility_mask -ne 0 -and
         $_.contact_eligibility_mask -ne 3)
    }).Count -ne 0 -or
    @($thumbReacquirePhase | Where-Object {
        $_.contact_eligibility_mask -eq 3
    }).Count -eq 0 -or
    @($thumbReacquirePhase | Where-Object {
        $_.constraint_active -and $_.active_finger_mask -eq 3 -and
        $_.active_binding_count -eq 1
    }).Count -eq 0 -or
    $thumbAcquireTransitions.Count -ne 1) {
    Fail "fresh-epoch Thumb+Index acquisition chain is incomplete"
}
$thumbReacquired = @($allTraces["FingerTransferRegrasp"].Main |
    Where-Object {
        $_.phase -eq "fresh_epoch_thumb_reference" -and
        $_.constraint_active
    })
$thumbReacquiredJoints = @($thumbReacquired.binding_joint_instance_id |
    Where-Object { $_ -ne 0 } | Sort-Object -Unique)
if ($thumbReacquired.Count -eq 0 -or
    @($thumbReacquired | Where-Object {
        $_.source_epoch -le $transferInitialEpoch -or -not $_.has_owner -or
        $_.active_binding_count -ne 1 -or $_.active_finger_mask -ne 3
    }).Count -ne 0 -or
    $thumbReacquiredJoints.Count -ne 1 -or
    $thumbReacquiredJoints[0] -eq $transferJoint) {
    Fail "fresh-epoch Thumb+Index physical reacquisition evidence is missing"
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
