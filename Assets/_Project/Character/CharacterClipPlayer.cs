using System;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace OpenCity.Character
{
    /// <summary>
    /// Plays the character pack's idle/run clips on the model's own Animator without an AnimatorController asset: a
    /// two-input <see cref="AnimationMixerPlayable"/> is blended by the motor's normalised speed, so a downloaded rig
    /// animates with nothing authored in the editor and a build with no clips simply keeps the model in its bind pose.
    ///
    /// Everything here is optional: a missing animator, a missing clip or an exception while building the graph logs once
    /// and disables the component, and gameplay is unaffected.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Animator))]
    public sealed class CharacterClipPlayer : MonoBehaviour
    {
        [SerializeField] AnimationClip _idle;
        [SerializeField] AnimationClip _run;
        [Tooltip("Motor the blend follows; found on the character root when empty.")]
        [SerializeField] CharacterMotor _motor;
        [Tooltip("Playback rate of the run clip at full speed, so footfalls roughly match the stride.")]
        [SerializeField] float _runRateAtFullSpeed = 1.35f;

        Animator _animator;
        PlayableGraph _graph;
        AnimationMixerPlayable _mixer;
        AnimationClipPlayable _runPlayable;
        bool _built;
        bool _failed;
        bool _warned;
        float _externalSpeed = -1f;

        /// <summary>Idle clip this player was built with; null when the pack has none.</summary>
        public AnimationClip IdleClip => _idle;

        /// <summary>Run/walk clip this player was built with; null when the pack has none.</summary>
        public AnimationClip RunClip => _run;

        /// <summary>True once the playable graph exists and is playing; the test seam for "a clip is actually playing".</summary>
        public bool GraphIsValid => _graph.IsValid();

        /// <summary>The clip that currently has more than half the blend weight; null while the graph is not built.</summary>
        public AnimationClip ActiveClip
        {
            get
            {
                if (!_built || !_mixer.IsValid()) return null;
                return _mixer.GetInputWeight(1) >= 0.5f && _run != null ? _run : _idle;
            }
        }

        /// <summary>Weight of the run input, 0 (idle) to 1 (full run).</summary>
        public float RunWeight => _mixer.IsValid() ? _mixer.GetInputWeight(1) : 0f;

        /// <summary>
        /// Wires the clips without a serialized reference; the bootstrap calls this right after AddComponent. Rebuilds
        /// the graph when it already exists, destroying the old one first so a reconfigure cannot leak a graph.
        /// </summary>
        public void Configure(AnimationClip idle, AnimationClip run, CharacterMotor motor)
        {
            Teardown();
            _idle = idle;
            _run = run;
            if (motor != null) _motor = motor;
            _failed = false;
            Build();
        }

        /// <summary>
        /// Plays at a fixed normalised speed instead of reading a motor. Traffic pedestrians have no CharacterMotor, so
        /// without this they would stand in their bind pose; a negative value hands control back to the motor.
        /// </summary>
        public void DriveAt(float normalizedSpeed)
        {
            _externalSpeed = normalizedSpeed;
            if (!_built) Build();
            if (_built) Apply(CurrentSpeed());
        }

        void Awake()
        {
            if (_animator == null) _animator = GetComponent<Animator>();
            if (_motor == null) _motor = GetComponentInParent<CharacterMotor>();
        }

        void OnEnable() => Build();

        void OnDisable() => Teardown();

        void OnDestroy() => Teardown();

        void Update()
        {
            if (!_built) return;
            Apply(CurrentSpeed());
        }

        float CurrentSpeed() => _externalSpeed >= 0f
            ? Mathf.Clamp01(_externalSpeed)
            : _motor != null ? Mathf.Clamp01(_motor.NormalizedSpeed) : 0f;

        void Build()
        {
            if (_built || _failed) return;
            if (_animator == null) _animator = GetComponent<Animator>();
            if (_animator == null || (_idle == null && _run == null))
            {
                _failed = true;
                return;
            }

            try
            {
                _graph = PlayableGraph.Create("OpenCityCharacter");
                _graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);

                AnimationPlayableOutput output = AnimationPlayableOutput.Create(_graph, "Animation", _animator);
                _mixer = AnimationMixerPlayable.Create(_graph, 2);

                if (_idle != null)
                {
                    AnimationClipPlayable idle = AnimationClipPlayable.Create(_graph, _idle);
                    _graph.Connect(idle, 0, _mixer, 0);
                }

                if (_run != null)
                {
                    _runPlayable = AnimationClipPlayable.Create(_graph, _run);
                    _graph.Connect(_runPlayable, 0, _mixer, 1);
                }

                output.SetSourcePlayable(_mixer);
                _graph.Play();
                _built = true;
                Apply(CurrentSpeed());
            }
            catch (Exception error)
            {
                _failed = true;
                Warn("could not build the clip graph; the character stays in its bind pose. " + error.Message);
                Teardown();
            }
        }

        void Apply(float speed)
        {
            if (!_mixer.IsValid()) return;

            _mixer.SetInputWeight(0, 1f - speed);
            _mixer.SetInputWeight(1, speed);
            if (_runPlayable.IsValid()) _runPlayable.SetSpeed(Mathf.Lerp(0.85f, _runRateAtFullSpeed, speed));
        }

        void Teardown()
        {
            if (_graph.IsValid()) _graph.Destroy();
            _built = false;
        }

        void Warn(string message)
        {
            if (_warned) return;
            _warned = true;
            Debug.LogWarning("[OpenCity] CharacterClipPlayer: " + message, this);
        }
    }
}
