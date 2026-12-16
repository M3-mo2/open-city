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

        /// <summary>Wires the clips without a serialized reference; the bootstrap calls this right after AddComponent.</summary>
        public void Configure(AnimationClip idle, AnimationClip run, CharacterMotor motor)
        {
            _idle = idle;
            _run = run;
            if (motor != null) _motor = motor;
            _built = false;
            _failed = false;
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
            float speed = _motor != null ? Mathf.Clamp01(_motor.NormalizedSpeed) : 0f;
            Apply(speed);
        }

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
                Apply(0f);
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
