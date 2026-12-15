# TASK: Character module (locomotion, animation layers, IK)

Repo: `M3-mo2/open-city`, branch `feat/character`, base `main`.
Target folder: `Assets/_Project/Character/` plus `Assets/_Project/Character/Config/` and
`Assets/_Project/Editor/Tests/CharacterTests.cs`.

Constraints: you cannot open Unity. Write code that compiles against Unity 6's API and keep the *decision logic* in
plain C# classes so EditMode tests can cover it without a scene or an Animator.

## Deliverables

1. `LocomotionConfig.cs` (`ScriptableObject`): walk/run/sprint speeds, acceleration and deceleration, turn speed
   (deg/s), ground snap distance, max slope, step height, jump impulse, air control factor.
2. `LocomotionStateMachine.cs` — pure C#, states: Idle, Walk, Run, Sprint, Air, Land. Transitions driven by
   (desired speed, grounded, vertical velocity). Exposes `Current`, `NormalizedSpeed`, `IsGrounded`. Testable.
3. `CharacterMotor.cs` (`MonoBehaviour`) — `CharacterController`-based movement on the state machine, gravity,
   ground snapping, slope limit, step offset, camera-relative input, and a coyote-time jump. No per-frame
   allocations.
4. `AnimationDirector.cs` (`MonoBehaviour`) — drives an `Animator` with parameters: `Speed` (float), `Grounded`
   (bool), `VerticalSpeed` (float), and two layers: `Locomotion` (1D blend tree) and `UpperBody` (aim, masked).
   It must degrade gracefully if the Animator or a parameter is missing (log once, keep running).
5. `FootIK.cs` (`MonoBehaviour`, `OnAnimatorIK`) — two-ray foot planting with pelvis lowering, clamped by config,
   disabled automatically if no Animator or no humanoid rig.
6. `InputReader.cs` — wraps Unity's Input System (`InputActionReference` fields), exposes
   `Move (Vector2)`, `Look (Vector2)`, `Sprint (bool)`, `Jump (pressed)`, `Interact (pressed)`, `EnterExitVehicle
   (pressed)`; raises them as events. Must work with the generated `PlayerControls` asset if present, otherwise
   from serialized action references — never `Input.GetAxis`.
7. `docs/ANIMATION.md` — the authoring contract: which Mixamo clips to download (idle, walk, run, sprint, jump,
   land, strafe L/R, turn L/R, enter/exit car, sit), how the Humanoid avatar is configured, the blend tree
   thresholds from `LocomotionConfig`, and the layer mask for UpperBody. Written for a human with Mixamo open.
8. `Assets/_Project/Editor/Tests/CharacterTests.cs` — tests for the state machine (idle→walk→run→sprint→air→land
   ordering, coyote time, no oscillation at the boundary) and for `NormalizedSpeed` clamping.

## Rules

- Assembly `OpenCity.Character` may only reference `OpenCity.Core`.
- No `Rigidbody`-driven character (we use `CharacterController`), no third-party controller asset.
- No allocations in `Update`; cache Animator hashes with `Animator.StringToHash` in `Awake`.
- One-line `<summary>` per public type explaining **why**, not what.
- Finish with the exact line: `=== TASK character END ===`
