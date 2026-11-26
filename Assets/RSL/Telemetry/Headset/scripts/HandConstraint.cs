using UnityEngine;

namespace RSL.Telemetry.Headset
{
    // RSL.Telemetry.Pose (a sibling namespace) would otherwise shadow UnityEngine.Pose here.
    using Pose = UnityEngine.Pose;

    public enum HandConstraintMode { Free, Push, PositionOnly, Turn, OrientationOnly, XOnly, YOnly, ZOnly }

    /// <summary>
    /// Maps the real hand pose to the virtual hand that the robot's relative clutch follows: only the part of
    /// the hand motion since the last Engage that the mode allows reaches the virtual hand. The mode and its
    /// axis stay fixed until the next Engage, like the robot keeps its command frame from clutch engage.
    /// Poses and axes share one frame (the XR tracking space); a zero axis locks the motion it would allow.
    /// </summary>
    public class HandConstraint
    {
        public HandConstraintMode Mode { get; private set; } = HandConstraintMode.Free;
        /// <summary>The mode's unit axis latched at the last Engage, or zero.</summary>
        public Vector3 Axis => _axis;

        Vector3 _axis;
        Pose _rawAtEngage = Pose.identity;
        Pose _virtualAtEngage = Pose.identity;

        /// <summary>Starts a new constrained stroke from the current virtual hand, so the virtual hand does not jump.</summary>
        public void Engage(Pose rawHand, HandConstraintMode mode, Vector3 axis)
        {
            _virtualAtEngage = Apply(rawHand);
            _rawAtEngage = rawHand;
            Mode = mode;
            _axis = axis.normalized;
        }

        /// <summary>The virtual hand for the current real hand pose.</summary>
        public Pose Apply(Pose rawHand)
        {
            Vector3 deltaPosition = rawHand.position - _rawAtEngage.position;
            Quaternion deltaRotation = rawHand.rotation * Quaternion.Inverse(_rawAtEngage.rotation);
            return new Pose(_virtualAtEngage.position + ConstrainPosition(deltaPosition),
                            ConstrainRotation(deltaRotation) * _virtualAtEngage.rotation);
        }

        Vector3 ConstrainPosition(Vector3 delta) => Mode switch
        {
            HandConstraintMode.Free or HandConstraintMode.PositionOnly => delta,
            HandConstraintMode.Push or HandConstraintMode.XOnly or HandConstraintMode.YOnly or HandConstraintMode.ZOnly
                => Vector3.Project(delta, _axis),
            _ => Vector3.zero,
        };

        Quaternion ConstrainRotation(Quaternion delta) => Mode switch
        {
            HandConstraintMode.Free or HandConstraintMode.OrientationOnly => delta,
            HandConstraintMode.Turn => Twist(delta, _axis),
            _ => Quaternion.identity,
        };

        /// <summary>The rotation of <paramref name="q"/> about <paramref name="axis"/> (swing-twist decomposition).</summary>
        static Quaternion Twist(Quaternion q, Vector3 axis)
        {
            Vector3 v = Vector3.Project(new Vector3(q.x, q.y, q.z), axis);
            var twist = new Vector4(v.x, v.y, v.z, q.w);
            if (twist.sqrMagnitude < 1e-12f) return Quaternion.identity;
            twist.Normalize();
            return new Quaternion(twist.x, twist.y, twist.z, twist.w);
        }
    }
}
