using TMPro;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

namespace RSL.Telemetry.Headset
{
    /// <summary>
    /// Marking menu for the right-hand constraint: hold the left grip, tilt the left stick towards a mode and
    /// release the grip to select it; releasing with the stick centred cancels. The selection takes effect at
    /// the next clutch engage, and a label above the left controller shows the mode whenever it is not Free.
    /// </summary>
    [RequireComponent(typeof(HeadsetPublisher))]
    public class ConstraintMenu : MonoBehaviour
    {
        // One item per stick direction, clockwise from up.
        static readonly (HandConstraintMode mode, string label)[] Items =
        {
            (HandConstraintMode.Free, "Free"),
            (HandConstraintMode.Push, "Push"),
            (HandConstraintMode.PositionOnly, "Position"),
            (HandConstraintMode.Turn, "Turn"),
            (HandConstraintMode.OrientationOnly, "Orientation"),
            (HandConstraintMode.XOnly, "X"),
            (HandConstraintMode.YOnly, "Y"),
            (HandConstraintMode.ZOnly, "Z"),
        };

        /// <summary>True while a menu exists: the left grip then belongs to it, not to other left-grip actions.</summary>
        public static bool OwnsLeftGrip { get; private set; }

        public float radius = 0.11f;
        public float ringHeight = 0.16f;
        public float stickDeadzone = 0.5f;
        public Color idleColor = Color.white;
        public Color highlightColor = new Color(1f, 0.8f, 0.2f);

        HeadsetPublisher _publisher;
        InputAction _grip, _stick, _position;
        Transform _trackingSpace, _head;
        // Visuals live under their own unscaled root: this component sits inside the scaled palm-menu canvas.
        GameObject _root;
        Transform _ring;
        TextMeshPro[] _labels;
        TextMeshPro _status;
        int _highlighted = -1;

        void OnEnable() => OwnsLeftGrip = true;
        void OnDisable() => OwnsLeftGrip = false;

        void Start()
        {
            _publisher = GetComponent<HeadsetPublisher>();
            var origin = FindAnyObjectByType<XROrigin>();
            if (InputSystem.actions)
            {
                _grip = InputSystem.actions.FindAction("XRI LeftHand/Grip");
                _stick = InputSystem.actions.FindAction("XRI LeftHand Interaction/Joystick");
                _position = InputSystem.actions.FindAction("XRI LeftHand/Position");
            }
            if (origin == null || _grip == null || _stick == null || _position == null)
            {
                Debug.LogWarning("ConstraintMenu: missing XR origin or left-hand input actions, menu disabled");
                enabled = false;
                return;
            }
            _trackingSpace = origin.CameraFloorOffsetObject.transform;
            _head = origin.Camera.transform;

            _root = new GameObject("Constraint Menu");
            _ring = new GameObject("Ring").transform;
            _ring.SetParent(_root.transform, false);
            _labels = new TextMeshPro[Items.Length];
            for (int i = 0; i < Items.Length; i++)
            {
                float angle = i * 2 * Mathf.PI / Items.Length;
                _labels[i] = WorldLabel.Create(_ring, Items[i].label, 0.25f);
                _labels[i].transform.localPosition = radius * new Vector3(Mathf.Sin(angle), Mathf.Cos(angle), 0);
            }
            _ring.gameObject.SetActive(false);
            _status = WorldLabel.Create(_root.transform, "", 0.18f);
        }

        void OnDestroy() => Destroy(_root);

        void Update()
        {
            Vector3 hand = _trackingSpace.TransformPoint(_position.ReadValue<Vector3>());
            bool gripHeld = _grip.ReadValue<float>() > 0.5f;

            if (gripHeld && !_ring.gameObject.activeSelf)
            {
                _ring.gameObject.SetActive(true);
                Highlight(-1);
            }
            else if (!gripHeld && _ring.gameObject.activeSelf)
            {
                if (_highlighted >= 0)
                    _publisher.constraintMode = Items[_highlighted].mode;
                _ring.gameObject.SetActive(false);
            }

            if (_ring.gameObject.activeSelf)
            {
                WorldLabel.Face(_ring, hand + Vector3.up * ringHeight, _head);
                int item = StickItem();
                if (item != _highlighted)
                {
                    Highlight(item);
                    if (item >= 0)
                        InputDevices.GetDeviceAtXRNode(XRNode.LeftHand).SendHapticImpulse(0, 0.3f, 0.02f);
                }
            }

            WorldLabel.Face(_status.transform, hand + Vector3.up * 0.05f, _head);
            _status.text = StatusText();
        }

        // The item the left stick points at, or -1 inside the dead zone.
        int StickItem()
        {
            Vector2 stick = _stick.ReadValue<Vector2>();
            if (stick.magnitude < stickDeadzone) return -1;
            float sector = Mathf.Atan2(stick.x, stick.y) * Items.Length / (2 * Mathf.PI);
            return (Mathf.RoundToInt(sector) + Items.Length) % Items.Length;
        }

        void Highlight(int item)
        {
            _highlighted = item;
            for (int i = 0; i < _labels.Length; i++)
                _labels[i].color = i == item ? highlightColor : idleColor;
        }

        // Shows the applied mode, and the selection if it waits for the next clutch engage.
        string StatusText()
        {
            HandConstraintMode active = _publisher.RightHandConstraint.Mode;
            HandConstraintMode selected = _publisher.constraintMode;
            if (selected != active) return $"{active} → {selected} next clutch";
            return active == HandConstraintMode.Free ? "" : active.ToString();
        }
    }
}
