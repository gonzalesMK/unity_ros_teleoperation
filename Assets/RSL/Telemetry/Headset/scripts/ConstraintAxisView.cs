using TMPro;
using Unity.XR.CoreUtils;
using UnityEngine;

namespace RSL.Telemetry.Headset
{
    /// <summary>
    /// Draws the active right-hand constraint at the end effector: a line along the axis the hand may move on,
    /// a ring around the axis it may turn about, and a label naming what is locked. It shows the same axis the
    /// constraint projects onto, latched at the last clutch engage.
    /// </summary>
    [RequireComponent(typeof(HeadsetPublisher))]
    public class ConstraintAxisView : MonoBehaviour
    {
        public Material lineMaterial;
        public float lineLength = 0.6f;
        public float ringRadius = 0.08f;
        public float lineWidth = 0.004f;
        public Color toolAxisColor = new Color(1f, 0.8f, 0.2f);

        const int RingSegments = 32;

        HeadsetPublisher _publisher;
        Transform _head;
        // Visuals live under their own unscaled root: this component sits inside the scaled palm-menu canvas.
        GameObject _root;
        LineRenderer _line;
        LineRenderer _ring;
        TextMeshPro _label;

        void Start()
        {
            _publisher = GetComponent<HeadsetPublisher>();
            var origin = FindAnyObjectByType<XROrigin>();
            if (origin == null)
            {
                Debug.LogWarning("ConstraintAxisView: no XR origin, axis view disabled");
                enabled = false;
                return;
            }
            _head = origin.Camera.transform;
            _root = new GameObject("Constraint Axis View");
            _line = MakeLine("Constraint Axis", 2, false);
            _ring = MakeLine("Constraint Ring", RingSegments, true);
            _label = WorldLabel.Create(_root.transform, "", 0.18f);
        }

        void OnDestroy() => Destroy(_root);

        void Update()
        {
            HandConstraint constraint = _publisher.RightHandConstraint;
            Transform endEffector = HeadsetPublisher.FindTfFrame(_publisher.endEffectorFrame);
            bool show = constraint.Mode != HandConstraintMode.Free && endEffector != null;
            Vector3 axis = _publisher.TrackingSpace != null
                ? _publisher.TrackingSpace.TransformDirection(constraint.Axis)
                : constraint.Axis;
            bool hasAxis = axis != Vector3.zero;

            _line.enabled = show && hasAxis && constraint.Mode != HandConstraintMode.Turn;
            _ring.enabled = show && hasAxis && constraint.Mode == HandConstraintMode.Turn;
            _label.gameObject.SetActive(show);
            if (!show) return;

            Vector3 center = endEffector.position;
            Color color = AxisColor(constraint.Mode);
            if (_line.enabled)
            {
                _line.startColor = _line.endColor = color;
                _line.SetPosition(0, center - axis * lineLength / 2);
                _line.SetPosition(1, center + axis * lineLength / 2);
            }
            if (_ring.enabled)
            {
                _ring.startColor = _ring.endColor = color;
                Vector3 u = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
                Vector3 v = Vector3.Cross(axis, u);
                for (int i = 0; i < RingSegments; i++)
                {
                    float angle = i * 2 * Mathf.PI / RingSegments;
                    _ring.SetPosition(i, center + ringRadius * (Mathf.Cos(angle) * u + Mathf.Sin(angle) * v));
                }
            }

            WorldLabel.Face(_label.transform, center + Vector3.up * 0.1f, _head);
            _label.color = color;
            _label.text = hasAxis || !NeedsAxis(constraint.Mode) ? LockText(constraint.Mode) : "locked: no axis in /tf";
        }

        Color AxisColor(HandConstraintMode mode) => mode switch
        {
            HandConstraintMode.XOnly => Color.red,
            HandConstraintMode.YOnly => Color.green,
            HandConstraintMode.ZOnly => Color.blue,
            _ => toolAxisColor,
        };

        static bool NeedsAxis(HandConstraintMode mode) =>
            mode != HandConstraintMode.PositionOnly && mode != HandConstraintMode.OrientationOnly;

        static string LockText(HandConstraintMode mode) => mode switch
        {
            HandConstraintMode.Turn or HandConstraintMode.OrientationOnly => "position locked",
            _ => "rotation locked",
        };

        LineRenderer MakeLine(string name, int points, bool loop)
        {
            var line = new GameObject(name).AddComponent<LineRenderer>();
            line.transform.SetParent(_root.transform, false);
            line.material = lineMaterial;
            line.useWorldSpace = true;
            line.positionCount = points;
            line.loop = loop;
            line.widthMultiplier = lineWidth;
            line.enabled = false;
            return line;
        }
    }
}
