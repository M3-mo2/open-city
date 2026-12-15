using System;

namespace OpenCity.AI
{
    /// <summary>Why a vehicle was or was not let into the junction box; the follower turns the value into an acceleration.</summary>
    public enum JunctionEntry
    {
        Entered = 0,
        BoxBusy = 1,
        ExitBlocked = 2,
        RedLight = 3,
        UnknownApproach = 4
    }

    /// <summary>
    /// A single-box junction gate: at most one vehicle inside, entry only when that vehicle's exit lane has room, so no
    /// vehicle ever waits inside the box on a lane it cannot leave. That "no hold and wait" rule is what makes the
    /// junction deadlock-free without a timeout or a priority hack.
    /// </summary>
    public sealed class Junction
    {
        struct Approach
        {
            public int Segment;
            public int ExitSegment;
            public int Group;
        }

        readonly TrafficLight m_Light;
        readonly Approach[] m_Approaches;
        int m_Inside;
        int m_InsideApproach;

        /// <summary>Builds a junction whose approaches vote through <paramref name="light"/>.</summary>
        public Junction(TrafficLight light, int approachCount)
        {
            m_Light = light ?? throw new ArgumentNullException(nameof(light));
            if (approachCount < 1) throw new ArgumentOutOfRangeException(nameof(approachCount));
            m_Approaches = new Approach[approachCount];
            for (int i = 0; i < approachCount; i++)
            {
                m_Approaches[i].Segment = -1;
                m_Approaches[i].ExitSegment = -1;
                m_Approaches[i].Group = Math.Min(i, light.GroupCount - 1);
            }

            m_Inside = 0;
        }

        /// <summary>Number of approaches this junction was built for.</summary>
        public int ApproachCount => m_Approaches.Length;

        /// <summary>Vehicle id currently occupying the box, or 0 when empty.</summary>
        public int InsideVehicle => m_Inside;

        /// <summary>Registers the stop-line segment, the exit lane and the signal group of one approach.</summary>
        public void SetApproach(int approach, int segment, int exitSegment, int group)
        {
            if (approach < 0 || approach >= m_Approaches.Length) throw new ArgumentOutOfRangeException(nameof(approach));
            m_Approaches[approach].Segment = segment;
            m_Approaches[approach].ExitSegment = exitSegment;
            m_Approaches[approach].Group = group;
        }

        /// <summary>Approach that owns a stop-line segment, or -1 when the segment does not meet this junction.</summary>
        public int ApproachForSegment(int segment)
        {
            for (int i = 0; i < m_Approaches.Length; i++)
                if (m_Approaches[i].Segment == segment) return i;
            return -1;
        }

        /// <summary>Lane a vehicle leaves this junction on from an approach, or -1 when unset.</summary>
        public int ExitForApproach(int approach) =>
            approach >= 0 && approach < m_Approaches.Length ? m_Approaches[approach].ExitSegment : -1;

        /// <summary>Signal group serving an approach.</summary>
        public int GroupForApproach(int approach) =>
            approach >= 0 && approach < m_Approaches.Length ? m_Approaches[approach].Group : 0;

        /// <summary>True when the light shows green to this approach.</summary>
        public bool IsGreenFor(int approach) =>
            m_Light.ColourOf(GroupForApproach(approach)) == SignalColour.Green;

        /// <summary>
        /// Tries to move one vehicle into the box. Refusal is returned as data so the follower can brake for the line
        /// instead of creeping into the junction.
        /// </summary>
        public JunctionEntry TryEnter(int vehicleId, int approach, bool exitHasRoom)
        {
            if (approach < 0 || approach >= m_Approaches.Length) return JunctionEntry.UnknownApproach;
            if (m_Inside != 0) return JunctionEntry.BoxBusy;
            if (!IsGreenFor(approach)) return JunctionEntry.RedLight;
            if (!exitHasRoom) return JunctionEntry.ExitBlocked; // never occupy the box without somewhere to go

            m_Inside = vehicleId;
            m_InsideApproach = approach;
            return JunctionEntry.Entered;
        }

        /// <summary>Frees the box; only the occupying vehicle can do it, which keeps a stray release from unblocking traffic.</summary>
        public void Release(int vehicleId)
        {
            if (m_Inside == 0 || m_Inside != vehicleId) return;
            m_Inside = 0;
            m_InsideApproach = -1;
        }

        /// <summary>
        /// Exit of the vehicle in the box, so the caller can decide whether the signal must hold; -1 when empty.
        /// </summary>
        public int BlockingExit => m_Inside == 0 ? -1 : ExitForApproach(m_InsideApproach);
    }
}
