using UnityEngine;

namespace OpenCity.AI
{
    /// <summary>The colour one signal group shows; amber exists so a car can stop before the line.</summary>
    public enum SignalColour
    {
        Red = 0,
        Amber = 1,
        Green = 2
    }

    /// <summary>Which part of the cycle the controller is in; every group change passes through <see cref="AllRed"/>.</summary>
    public enum SignalPhase
    {
        Green = 0,
        Amber = 1,
        AllRed = 2
    }

    /// <summary>
    /// A group-based signal cycle: one group green at a time, amber, then a full all-red clearance before the next group,
    /// and a green held while the junction exit is blocked so a car is never waved into a full box.
    /// </summary>
    public sealed class TrafficLight
    {
        readonly AIConfig m_Config;
        readonly SignalColour[] m_Colours;

        /// <summary>Starts the cycle on group 0, green, with every other group red.</summary>
        public TrafficLight(int groupCount, AIConfig config)
        {
            if (groupCount < 1) throw new System.ArgumentOutOfRangeException(nameof(groupCount));
            m_Config = config ?? throw new System.ArgumentNullException(nameof(config));
            m_Colours = new SignalColour[groupCount];
            GroupCount = groupCount;
            ApplyColours();
        }

        /// <summary>How many approach groups share this junction; a four-way is normally two.</summary>
        public int GroupCount { get; }

        /// <summary>Current phase of the cycle.</summary>
        public SignalPhase Phase { get; private set; }

        /// <summary>Seconds spent in the current phase; exposed so tests can assert exact clearance windows.</summary>
        public float PhaseTime { get; private set; }

        /// <summary>Group currently allowed through, or -1 during amber and all-red.</summary>
        public int GreenGroup => Phase == SignalPhase.Green ? m_ActiveGroup : -1;

        int m_ActiveGroup;

        /// <summary>Colour shown to a group right now.</summary>
        public SignalColour ColourOf(int group) =>
            group >= 0 && group < m_Colours.Length ? m_Colours[group] : SignalColour.Red;

        /// <summary>True while every group is red, the window in which a car already in the box can clear it.</summary>
        public bool IsAllRed => Phase == SignalPhase.AllRed;

        /// <summary>
        /// One frame of the cycle. Green holds past <c>minGreen</c> while <paramref name="exitBlocked"/> is true, because
        /// switching then would strand a car across the box and deadlock the cross traffic; <paramref name="keepGreen"/>
        /// extends a green that is still serving arrivals, up to <c>maxGreen</c>.
        /// </summary>
        public void Tick(float dt, bool exitBlocked, bool keepGreen = false)
        {
            if (dt <= 0f) return;
            PhaseTime += dt;

            switch (Phase)
            {
                case SignalPhase.Green:
                    if (exitBlocked) return; // queue-aware hold: never switch into a blocked exit
                    if (PhaseTime >= m_Config.minGreenSeconds)
                    {
                        if (keepGreen && PhaseTime < m_Config.maxGreenSeconds) return;
                        Enter(SignalPhase.Amber);
                    }

                    break;

                case SignalPhase.Amber:
                    if (PhaseTime >= m_Config.amberSeconds) Enter(SignalPhase.AllRed);
                    break;

                case SignalPhase.AllRed:
                    if (PhaseTime >= m_Config.allRedClearanceSeconds)
                    {
                        m_ActiveGroup = (m_ActiveGroup + 1) % GroupCount;
                        Enter(SignalPhase.Green);
                    }

                    break;
            }
        }

        void Enter(SignalPhase phase)
        {
            Phase = phase;
            PhaseTime = 0f;
            ApplyColours();
        }

        void ApplyColours()
        {
            for (int i = 0; i < m_Colours.Length; i++) m_Colours[i] = SignalColour.Red;
            switch (Phase)
            {
                case SignalPhase.Green:
                    m_Colours[m_ActiveGroup] = SignalColour.Green;
                    break;
                case SignalPhase.Amber:
                    m_Colours[m_ActiveGroup] = SignalColour.Amber;
                    break;
            }
        }
    }
}
