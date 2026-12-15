using System;
using System.Collections.Generic;
using UnityEngine;

namespace OpenCity.AI
{
    /// <summary>Which way a lane leaves a segment; U-turns are never offered because a one-way lane has no reverse edge.</summary>
    public enum LaneTurn
    {
        Straight = 0,
        Left = 1,
        Right = 2,
        UTurn = 3
    }

    /// <summary>One directed lane edge with its geometry and limit, immutable once linked so a frame can never tear it.</summary>
    public sealed class LaneSegment
    {
        int[] m_Successors = Array.Empty<int>();

        internal LaneSegment(int index, int from, int to, int laneId, Vector3 start, Vector3 end, float speedLimit)
        {
            Index = index;
            From = from;
            To = to;
            LaneId = laneId;
            Start = start;
            End = end;
            Vector3 delta = end - start;
            Length = delta.magnitude;
            Forward = Length > 0.0001f ? delta / Length : Vector3.forward;
            SpeedLimit = speedLimit;
        }

        /// <summary>Index of this segment inside its graph.</summary>
        public int Index { get; }

        /// <summary>Node the lane starts at.</summary>
        public int From { get; }

        /// <summary>Node the lane ends at.</summary>
        public int To { get; }

        /// <summary>Lane id within the road, so two directions of one street never share a lane.</summary>
        public int LaneId { get; }

        /// <summary>Start of the centreline, world space.</summary>
        public Vector3 Start { get; }

        /// <summary>End of the centreline, world space.</summary>
        public Vector3 End { get; }

        /// <summary>Unit direction from start to end.</summary>
        public Vector3 Forward { get; }

        /// <summary>Centreline length, m.</summary>
        public float Length { get; }

        /// <summary>Posted limit, m/s.</summary>
        public float SpeedLimit { get; }

        /// <summary>Curvature estimate, 1/m; 0 is straight and is what the curve speed cap reads.</summary>
        public float Curvature { get; internal set; }

        /// <summary>Segments this one may be left for. Never contains a U-turn onto a one-way lane.</summary>
        public int SuccessorCount => m_Successors.Length;

        /// <summary>Successor segment index at <paramref name="i"/>, or -1 outside the range.</summary>
        public int Successor(int i) => i >= 0 && i < m_Successors.Length ? m_Successors[i] : -1;

        /// <summary>Point at a distance along the centreline; used by the router and by gizmos.</summary>
        public Vector3 PointAt(float distance)
        {
            float t = Length > 0.0001f ? Mathf.Clamp01(distance / Length) : 0f;
            return Start + (End - Start) * t;
        }

        /// <summary>Turn classification from this lane into <paramref name="next"/>, by heading change only.</summary>
        public LaneTurn TurnTo(LaneSegment next)
        {
            if (next == null) return LaneTurn.Straight;
            float dot = Vector3.Dot(Forward, next.Forward);
            if (dot > 0.7071f) return LaneTurn.Straight;
            if (dot < -0.7071f) return LaneTurn.UTurn;
            float cross = Forward.x * next.Forward.z - Forward.z * next.Forward.x;
            return cross > 0f ? LaneTurn.Left : LaneTurn.Right;
        }

        internal void SetSuccessors(int[] successors) => m_Successors = successors ?? Array.Empty<int>();

        internal void SetCurvature(float curvature) => Curvature = Mathf.Max(0f, curvature);
    }

    /// <summary>
    /// The directed lane network as flat arrays: nodes, segments and their links, so routing is an index walk instead of
    /// a scene query and a chunk can be authored, tested and hot-swapped without a physics scene.
    /// </summary>
    public sealed class LaneGraph
    {
        readonly List<Vector3> m_Nodes = new List<Vector3>(64);
        readonly List<LaneSegment> m_Segments = new List<LaneSegment>(128);

        /// <summary>Number of nodes in the graph.</summary>
        public int NodeCount => m_Nodes.Count;

        /// <summary>Number of directed segments in the graph.</summary>
        public int SegmentCount => m_Segments.Count;

        /// <summary>Node position by index; used by authoring tools and tests.</summary>
        public Vector3 NodePosition(int node) => m_Nodes[node];

        /// <summary>Segment by index.</summary>
        public LaneSegment Segment(int index) => m_Segments[index];

        /// <summary>Adds a node and returns its index; nodes are shared by every lane that meets there.</summary>
        public int AddNode(Vector3 position)
        {
            m_Nodes.Add(position);
            return m_Nodes.Count - 1;
        }

        /// <summary>Adds one directed lane; call <see cref="Link"/> afterwards so both ends agree on their successor.</summary>
        public int AddSegment(int from, int to, int laneId, float speedLimit, float curvature = 0f)
        {
            if (from < 0 || from >= m_Nodes.Count) throw new ArgumentOutOfRangeException(nameof(from));
            if (to < 0 || to >= m_Nodes.Count) throw new ArgumentOutOfRangeException(nameof(to));
            if (from == to) throw new ArgumentException("A lane cannot start and end at the same node.", nameof(to));

            var segment = new LaneSegment(m_Segments.Count, from, to, laneId, m_Nodes[from], m_Nodes[to],
                Mathf.Max(0.1f, speedLimit));
            segment.SetCurvature(curvature);
            m_Segments.Add(segment);
            return segment.Index;
        }

        /// <summary>
        /// Convenience for a two-way street: forward lane on <paramref name="laneId"/>, reverse on +1. The two lanes are
        /// deliberately not linked to each other, because that link would be the U-turn the router must never take.
        /// </summary>
        public void AddTwoWay(int from, int to, int laneId, float speedLimit, out int forward, out int reverse)
        {
            forward = AddSegment(from, to, laneId, speedLimit);
            reverse = AddSegment(to, from, laneId + 1, speedLimit);
        }

        /// <summary>Makes <paramref name="successors"/> the exits of <paramref name="segment"/>, replacing any previous set.</summary>
        public void Link(int segment, params int[] successors)
        {
            if (segment < 0 || segment >= m_Segments.Count) throw new ArgumentOutOfRangeException(nameof(segment));
            int[] copy = successors == null || successors.Length == 0 ? Array.Empty<int>() : (int[])successors.Clone();
            for (int i = 0; i < copy.Length; i++)
                if (copy[i] < 0 || copy[i] >= m_Segments.Count) throw new ArgumentOutOfRangeException(nameof(successors));
            m_Segments[segment].SetSuccessors(copy);
        }

        /// <summary>
        /// Best forward exit from a segment: the successor closest to straight on, with any lane that turns back onto the
        /// segment's own start node excluded. Returns -1 at a dead end, which the follower reads as "stop, do not U-turn".
        /// </summary>
        public int BestSuccessor(int segment)
        {
            if (segment < 0 || segment >= m_Segments.Count) return -1;
            LaneSegment current = m_Segments[segment];
            float best = -2f;
            int bestIndex = -1;

            for (int i = 0; i < current.SuccessorCount; i++)
            {
                int candidate = current.Successor(i);
                if (candidate < 0) continue;
                LaneSegment next = m_Segments[candidate];
                if (next.To == current.From) continue; // U-turn onto the lane we came from
                float dot = Vector3.Dot(current.Forward, next.Forward);
                if (dot > best)
                {
                    best = dot;
                    bestIndex = candidate;
                }
            }

            return bestIndex;
        }

        /// <summary>Successor for a specific turn, or -1 when the lane does not offer it (a dead end, or a banned U-turn).</summary>
        public int SuccessorForTurn(int segment, LaneTurn turn)
        {
            if (segment < 0 || segment >= m_Segments.Count) return -1;
            LaneSegment current = m_Segments[segment];
            for (int i = 0; i < current.SuccessorCount; i++)
            {
                int candidate = current.Successor(i);
                if (candidate < 0) continue;
                LaneSegment next = m_Segments[candidate];
                if (next.To == current.From) continue;
                if (current.TurnTo(next) == turn) return candidate;
            }

            return -1;
        }

    }

    /// <summary>
    /// Walks a <see cref="LaneGraph"/> forward by arc length and stops at a dead end instead of inventing a U-turn, which
    /// is what keeps a spawned car from driving back down a one-way lane.
    /// </summary>
    public sealed class LaneRouter
    {
        readonly LaneGraph m_Graph;

        /// <summary>Creates a router standing at the start of <paramref name="segment"/>.</summary>
        public LaneRouter(LaneGraph graph, int segment)
        {
            m_Graph = graph ?? throw new ArgumentNullException(nameof(graph));
            if (segment < 0 || segment >= graph.SegmentCount) throw new ArgumentOutOfRangeException(nameof(segment));
            Segment = segment;
            Along = 0f;
        }

        /// <summary>Segment currently occupied.</summary>
        public int Segment { get; private set; }

        /// <summary>Distance travelled into the current segment, m.</summary>
        public float Along { get; private set; }

        /// <summary>True when the router reached a segment with no forward exit and clamped at its end.</summary>
        public bool Stopped { get; private set; }

        /// <summary>Metres left on the current segment.</summary>
        public float Remaining => m_Graph.Segment(Segment).Length - Along;

        /// <summary>Current world position along the lane.</summary>
        public Vector3 Position => m_Graph.Segment(Segment).PointAt(Along);

        /// <summary>Current lane heading.</summary>
        public Vector3 Forward => m_Graph.Segment(Segment).Forward;

        /// <summary>
        /// Consumes <paramref name="metres"/> of travel, crossing into successors as needed. Returns false when the
        /// route ends in a dead end; the router then sits at the end of the last segment with <see cref="Stopped"/> set.
        /// </summary>
        public bool Advance(float metres)
        {
            if (metres <= 0f) return !Stopped;
            float left = metres;
            int guard = 0;

            while (left > 0f && guard++ < 64)
            {
                LaneSegment current = m_Graph.Segment(Segment);
                float room = current.Length - Along;
                if (left < room)
                {
                    Along += left;
                    return true;
                }

                left -= room;
                int next = m_Graph.BestSuccessor(Segment);
                if (next < 0)
                {
                    Along = current.Length;
                    Stopped = true;
                    return false;
                }

                Segment = next;
                Along = 0f;
                Stopped = false;
            }

            return !Stopped;
        }

        /// <summary>Puts the router back on a segment, e.g. after a respawn.</summary>
        public void Reset(int segment, float along = 0f)
        {
            Segment = segment;
            Along = Mathf.Clamp(along, 0f, m_Graph.Segment(segment).Length);
            Stopped = false;
        }
    }
}
