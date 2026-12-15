# TASK: Vehicle module (raycast vehicle, no WheelCollider)

Repo: `M3-mo2/open-city`, branch `feat/vehicle`, base `main`.
Target folder: `Assets/_Project/Vehicle/`. You may add `Assets/_Project/Vehicle/Config/` ScriptableObject classes and
`Assets/_Project/Editor/Tests/VehicleTests.cs`.

You cannot open Unity. Write code that compiles against the Unity 6 API as documented, keep it small, and put every
number in a ScriptableObject so a designer can tune it. CI compiles it later; correctness of the *math* is what this
task is judged on, and the EditMode tests must run without a scene.

## Deliverables

1. `VehicleConfig.cs` — `ScriptableObject` with: mass, wheelbase, track width, centre of mass offset, suspension
   rest length / spring rate / damper, tyre friction curve (AnimationCurve), engine torque curve, gear ratios,
   final drive, max steer angle, brake torque, drag/downforce coefficients.
2. `Suspension.cs` — pure struct/class doing the raycast spring-damper math: given compression and compression
   velocity, return force; clamp against bump stop. **No MonoBehaviour**, so it is unit-testable.
3. `TyreModel.cs` — Pacejka-lite: given slip angle and normal load, return lateral force via a magic-formula-ish
   curve with configurable peak and falloff; given longitudinal slip, return traction, respecting a friction
   circle. Pure math, testable.
4. `Gearbox.cs` — gear selection with hysteresis (no gear hunting), clutch engagement, RPM from wheel speed,
   auto shift up/down rules from the config curve. Pure logic, testable.
5. `VehicleController.cs` — `MonoBehaviour` gluing the above: 4 suspension raycasts, per-wheel forces applied with
   `Rigidbody.AddForceAtPosition`, steering, throttle/brake from `InputActionReference`, anti-roll bars, and
   `FixedUpdate` only. Zero allocations per frame (no LINQ, no `new` in the loop, cached arrays).
6. `VehicleCameraRig.cs` — chase camera with spring-damper smoothing and speed-based FOV, no Cinemachine dependency
   (Cinemachine is in the manifest but this must work without it).
7. `Assets/_Project/Editor/Tests/VehicleTests.cs` — EditMode tests for: spring force at rest equals weight share,
   bump stop clamps, gearbox does not hunt on a noisy speed signal, tyre force saturates at the friction circle,
   RPM from wheel speed is correct for a known ratio.

## Rules

- Assembly: `OpenCity.Vehicle` may only reference `OpenCity.Core`.
- Units are SI: metres, kilograms, seconds, newtons, radians internally.
- No `WheelCollider`, no `CharacterController`, no physics materials created at runtime.
- Every public type has a one-line `<summary>` saying **why** it exists (the review rejects "what" comments).
- Do not touch other modules.
- Finish with the exact line: `=== TASK vehicle END ===`
