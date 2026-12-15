# Character animation contract

This document is the hand-off between code and the person staring at Mixamo. If the Animator disagrees with it,
the code wins: `LocomotionConfig` and `AnimationDirector` are the source of truth for thresholds and parameter names.

## 1. Clips to download (Mixamo)

Every clip: **In Place = ON**, **Trim = ON**, **30 fps**, **Without Skin**, FBX Binary. Keep the original Mixamo names
so the importer and the Animator state names stay searchable.

| Purpose | Mixamo search | Suggested clip | Notes |
| --- | --- | --- | --- |
| Idle | "idle" | `Idle` / `Breathing Idle` | Neutral, arms slightly down, no prop |
| Walk | "walk" | `Walking` | Forward walk, no root motion |
| Run | "run" | `Running` | Forward run, no root motion |
| Sprint | "sprint" | `Sprint` / `Fast Run` | Forward, leaning |
| Jump start | "jump" | `Jumping Up` | First ~0.3 s only, feet leaving ground |
| Jump loop | "fall" | `Falling Idle` | Airborne loop |
| Land | "land" | `Landing` | Soft landing, 0.2–0.4 s |
| Strafe L | "strafe" | `Left Strafe Walking` | Must be in-place and looping |
| Strafe R | "strafe" | `Right Strafe Walking` | Same length as strafe L |
| Turn L | "turn" | `Left Turn 90` | Optional; only for planted turns |
| Turn R | "turn" | `Right Turn 90` | Optional |
| Enter car | "car" | `Open Car Door` / `Entering Car` | Swap to a real door clip later |
| Exit car | "car" | `Exiting Car` | |
| Sit | "sit" | `Sitting Idle` | Used for passenger/bench poses |

Do **not** download anything with "root motion" in the name or clips that translate the hips. Root motion is not
consumed by `CharacterMotor`; a translating clip will slide the feet.

## 2. Humanoid avatar

1. Select each FBX → **Rig** tab → Animation Type **Humanoid** → Avatar Definition **Create From This Model**.
2. Open **Configure…** and confirm: hips, spine/chest/neck/head green; both clavicles, upper arms, lower arms,
   hands green; both upper legs, lower legs, feet, toes green. Fix any red bone by dragging the matching transform.
3. **Pose → Sample Bind-pose** then **Enforce T-Pose**, then **Save**. A bad avatar shows up later as feet that
   point 45° outward during IK — fix it here, not in code.
4. On the **Animation** tab of every clip: Loop Time ON for idle/walk/run/sprint/strafe, OFF for jump/land/turn;
   Bake Into Pose **OFF** for Root Transform Position (Y) only if the clip has vertical bounce you want, otherwise
   on. **Root Transform Rotation: Bake Into Pose ON** for all forward locomotion.
5. Compression: **Optimal**, rotation error ≤ 0.5°, position error ≤ 0.5 cm. Keyframe reduction on for strafes.

## 3. Animator controller

Create `Assets/_Project/Character/PlayerAnimator.controller`, assign the shared Humanoid avatar, and add exactly
these parameters. Names are hashed in `AnimationDirector.Awake`; renaming one silently disables that channel.

| Parameter | Type | Written by |
| --- | --- | --- |
| `Speed` | Float | `AnimationDirector`, normalized 0..1 |
| `Grounded` | Bool | `AnimationDirector` |
| `VerticalSpeed` | Float | `AnimationDirector`, m/s (negative = falling) |

### Layer 0 — `Locomotion` (weight 1, IK Pass ON)

`Base` state holds a **1D Blend Tree** on `Speed`:

| Motion | Threshold |
| --- | --- |
| Idle | 0.00 |
| Walk | 0.23 |
| Run | 0.60 |
| Sprint | 1.00 |

Thresholds are `LocomotionConfig.NormalizeSpeed` of walk/run/sprint (1.6 / 4.2 / 7 m/s with defaults). If a designer
changes those speeds, update the three thresholds; `LocomotionConfig.NormalizedThresholds` prints the right values.

Air and land are driven by `Grounded` and `VerticalSpeed`, not by `Speed`:

```
Base (blend tree) --Grounded==false--> Air (Falling Idle loop)
Air --Grounded==true--> Land (Landing, exit time 0.9) --> Base
Base --Grounded==false && VerticalSpeed > 3--> JumpStart --> Air
```

Transitions: **Has Exit Time OFF** on all of them, transition duration 0.1 s, Interruption Source = Destination.
`Land` uses exit time because `LocomotionStateMachine.Land` already holds for `LandRecoveryTime` (0.12 s) — set the
clip's exit so the two line up.

### Layer 1 — `UpperBody` (weight driven, Blending = Override, IK Pass OFF)

Mask named `UpperBodyMask`. Add bones: `Spine`, `Spine1`, `Spine2`, `Chest`, `Neck`, `Head`, `LeftShoulder`,
`LeftArm`, `LeftForeArm`, `LeftHand`, `RightShoulder`, `RightArm`, `RightForeArm`, `RightHand`. **No** hips, legs,
or toes. This is what lets the aim pose play while the legs keep running.

Weight is driven from code: `AnimationDirector.SetAiming(true)` fades 0→1 over `_aimBlendTime`; `FootIK` is on
Layer 0 only so aiming never fights foot planting.

States: `AimIdle`, `AimWalk` (blend tree on `Speed`, same thresholds), `AimTurn`. The layer's default state is
empty/`AimIdle` at weight 0, so nothing renders until aim is requested.

## 4. Setup on the player prefab

1. `CharacterController`: height 1.8, radius 0.3, center (0, 0.9, 0), slope limit and step offset are overwritten
   from `LocomotionConfig` at Awake — do not hand-tune them on the prefab.
2. `CharacterMotor`: assign the `LocomotionConfig` asset, the `InputReader`, and the camera transform (Cinemachine
   follow target's transform, not the vcam).
3. `AnimationDirector`: assign the Animator and the motor.
4. `FootIK`: assign the Animator, motor and config. Requires a Humanoid avatar and **IK Pass** on Layer 0. The
   component disables itself if the rig is Generic or the Animator is missing.
5. Ground layers: set `FootIK` and `CharacterMotor` ground masks to everything except the player layer.

## 5. State table (code, for reference)

| State | Entered when | Exits to |
| --- | --- | --- |
| `Idle` | grounded, speed < `StopSpeed` (0.1) | Walk when speed > 0.1 |
| `Walk` | grounded, speed < `WalkToRunSpeed` (2.9) | Idle / Run |
| `Run` | grounded, speed ≥ 2.9 + hysteresis | Walk / Sprint |
| `Sprint` | grounded, speed ≥ `RunToSprintSpeed` (5.6) + hysteresis | Run |
| `Air` | `Grounded == false` | Land on ground contact |
| `Land` | ground contact after `Air`, held for `LandRecoveryTime` | Idle/Walk/Run/Sprint by speed |

Hysteresis (`SpeedHysteresis`, 0.25 m/s) means a speed hovering exactly at 2.9 m/s cannot flip Walk↔Run every frame.

## 6. Acceptance checklist

- [ ] Walk at 1.6 m/s looks like walking, not moon-walking (blend threshold 0.23).
- [ ] Sprint at 7 m/s does not foot-slide on flat ground.
- [ ] Jump from a kerb still plays `JumpStart` (coyote 0.12 s).
- [ ] Landing on a stair edge plants one foot and lowers the hips, no floating.
- [ ] Aiming raises only the upper body; legs keep the run cycle.
- [ ] No `Debug.Log` spam when the Animator is missing — exactly one warning.
