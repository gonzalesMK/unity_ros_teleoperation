using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using RosMessageTypes.Geometry;
using RosMessageTypes.Tf2;
using RosMessageTypes.Std;
using Unity.Robotics.ROSTCPConnector.ROSGeometry;
using TMPro;
using UvgRos;
using UvgRos.TF2;
using Unity.XR.CoreUtils;

namespace RSL.Telemetry.Headset
{
    // RSL.Telemetry.Pose (a sibling namespace) would otherwise shadow UnityEngine.Pose here.
    using Pose = UnityEngine.Pose;

    public class HeadsetPublisher : MonoBehaviour
    {
        public string unityFrame = "vr_origin";
        public string headsetFrame = "headset";
        public string handFrameLeft = "hand_left";
        public string poseTopic = "/quest/pose";
        public TextMeshProUGUI decimatorText;

        public InputActionReference headsetPose;
        public InputActionReference headsetRotation;
        public InputActionReference handPoseLeft;
        public InputActionReference handRotationLeft;
        public InputActionReference handPoseRight;
        public InputActionReference handRotationRight;

        [Header("Right hand constraint")]
        [Tooltip("Selected constraint; it takes effect at the next right-grip clutch engage.")]
        public HandConstraintMode constraintMode = HandConstraintMode.Free;
        public string endEffectorFrame = "dynaarm_END_EFFECTOR";
        [Tooltip("Gripper approach axis in the end-effector frame, in ROS x/y/z, used by Push and Turn.")]
        public Vector3 toolAxis = new Vector3(0, 1, 0);
        [Tooltip("Robot command frame whose axes XOnly/YOnly/ZOnly follow.")]
        public string commandFrame = "control_frame";
        public string constraintTopic = "/quest/teleop_constraint";
        public HandConstraint RightHandConstraint { get; } = new HandConstraint();
        /// <summary>The XR tracking space (vr_origin) that the hand poses and constraint axes are in.</summary>
        public Transform TrackingSpace => trackingSpace;

        // State 0 is checked; TF is the default representation.
        private bool _publishTf = true;
        private bool _publishPoseStamped = false;
        public void SetPublishTf(bool enabled) => _publishTf = enabled;
        public void SetPublishPoseStamped(bool enabled) => _publishPoseStamped = enabled;

        // StateButton callbacks: state 0 = on (check icon), 1 = off.
        public void OnPublishTfState(int state) => SetPublishTf(state == 0);
        public void OnPublishPoseStampedState(int state) => SetPublishPoseStamped(state == 0);

        private Transform root;
        // Head and hand poses are in XR tracking space, which XRStateManager moves
        // away from the world origin to keep the scene fixed across recenters.
        private Transform trackingSpace;
        private string handFrameRight = "hand_right";
        private UvgRosConnection ros;
        private UvgRosPublisher<PoseStampedMsg> _posePublisher;
        private UvgRosPublisher<PoseStampedMsg> _leftPosePublisher;
        private UvgRosPublisher<PoseStampedMsg> _rightPosePublisher;
        private UvgRosPublisher<PoseStampedMsg> _rightRawPosePublisher;
        private UvgRosPublisher<StringMsg> _constraintPublisher;
        // Same action and threshold as the robot's clutch (grip button in JoystickManager).
        private InputAction _clutch;
        private bool _wasClutched;
        private UvgRosPublisher<TFMessageMsg> _tfPublisher;
        private TFMessageMsg tfMsg;
        private PoseStampedMsg headsetPoseMsg;
        private PoseStampedMsg leftHandMsg;
        private PoseStampedMsg rightHandMsg;

        private HeaderMsg headsetHeader;
        private float _nextPosePublishAttempt;

        private string rootFrame;
        private int _decimator = 1;
        private int _frameCounter = 0;

        void Start()
        {
            ros = UvgRosConnection.GetOrCreateInstance();

            handFrameRight = handFrameLeft.Replace("left", "right");

            var rootObject = GameObject.FindWithTag("root");
            root = rootObject != null ? rootObject.transform : null;
            XROrigin xrOrigin = FindAnyObjectByType<XROrigin>();
            if (xrOrigin != null && xrOrigin.CameraFloorOffsetObject != null)
                trackingSpace = xrOrigin.CameraFloorOffsetObject.transform;
            else
                Debug.LogWarning("HeadsetPublisher: no XROrigin camera offset found, publishing poses relative to the world origin");
            if (root == null)
            {
                Debug.LogError("Root not found");
                rootFrame = "odom"; // default to odom if no root is found
            }
            else
            {
                var attachment = root.GetComponent<TF2Attachment>();
                rootFrame = attachment != null ? attachment.FrameID : "odom";
            }
            // /tf: eager Publish, NOT LazyPublish -- /tf always has other
            // publishers, which get_subscriptions' demand check excludes,
            // so a lazy /tf would never open. It is a deliberate fan-in
            // topic; just always publish.
            _tfPublisher = ros.Publish<TFMessageMsg>("/tf");
            _constraintPublisher = ros.LazyPublish<StringMsg>(constraintTopic);
            if (InputSystem.actions)
                _clutch = InputSystem.actions.FindAction("XRI RightHand/Grip");

            if (decimatorText != null)
                decimatorText.text = "TF Decimator: " + _decimator;

        }

        void Update()
        {
            if (!_publishTf && !_publishPoseStamped) return;
            // For better performance we can choose to only publish every nth frame
            _frameCounter++;
            if (_frameCounter % _decimator != 0)
                return;

            _frameCounter = 0;
            long ticks = System.DateTime.UtcNow.Ticks - 621355968000000000L;
            headsetHeader = new HeaderMsg();
            headsetHeader.frame_id = unityFrame;
            headsetHeader.stamp.sec = (int)(ticks / System.TimeSpan.TicksPerSecond);
            headsetHeader.stamp.nanosec = (uint)((ticks % System.TimeSpan.TicksPerSecond) * 100);

            // TF publishing (preferred means of poses, but sometimes weird with timing)
            tfMsg = new TFMessageMsg();
            tfMsg.transforms = new TransformStampedMsg[5];
            tfMsg.transforms[0] = new TransformStampedMsg();
            HeaderMsg rootHeader = new HeaderMsg();
            rootHeader.frame_id = rootFrame;
            rootHeader.stamp = headsetHeader.stamp;
            // Publish the pose from odom to unity center
            tfMsg.transforms[0].header = rootHeader;
            tfMsg.transforms[0].child_frame_id = unityFrame;
            tfMsg.transforms[0].transform = new TransformMsg();
            tfMsg.transforms[0].transform.translation = new Vector3Msg();
            tfMsg.transforms[0].transform.rotation = new QuaternionMsg();
            Vector3 trackingPosition = trackingSpace != null ? trackingSpace.position : Vector3.zero;
            Quaternion trackingRotation = trackingSpace != null ? trackingSpace.rotation : Quaternion.identity;
            tfMsg.transforms[0].transform.translation = (root != null ? root.InverseTransformPoint(trackingPosition) : trackingPosition).To<FLU>();
            tfMsg.transforms[0].transform.rotation = ((root != null ? Quaternion.Inverse(root.rotation) : Quaternion.identity) * trackingRotation).To<FLU>();

            // Publish the headset to unity center
            tfMsg.transforms[1] = new TransformStampedMsg();
            tfMsg.transforms[1].header = headsetHeader;
            tfMsg.transforms[1].child_frame_id = headsetFrame;
            tfMsg.transforms[1].transform = new TransformMsg();
            tfMsg.transforms[1].transform.translation = new Vector3Msg();
            tfMsg.transforms[1].transform.rotation = new QuaternionMsg();
            tfMsg.transforms[1].transform.rotation.w = 1;

            // Publish the left hand to unity center
            tfMsg.transforms[2] = new TransformStampedMsg();
            tfMsg.transforms[2].header = headsetHeader;
            tfMsg.transforms[2].child_frame_id = handFrameLeft;
            tfMsg.transforms[2].transform = new TransformMsg();

            // Publish the right hand to unity center
            tfMsg.transforms[3] = new TransformStampedMsg();
            tfMsg.transforms[3].header = headsetHeader;
            tfMsg.transforms[3].child_frame_id = handFrameRight;
            tfMsg.transforms[3].transform = new TransformMsg();

            // The real right hand, for debugging; transforms[3] carries the constrained virtual hand.
            tfMsg.transforms[4] = new TransformStampedMsg();
            tfMsg.transforms[4].header = headsetHeader;
            tfMsg.transforms[4].child_frame_id = handFrameRight + "_raw";
            tfMsg.transforms[4].transform = new TransformMsg();

            QuaternionMsg quaternion = headsetRotation.action.ReadValue<Quaternion>().To<FLU>();

            if(quaternion.From<FLU>().Equals(default))
                quaternion.w = 1;


            tfMsg.transforms[1].transform.translation = headsetPose.action.ReadValue<Vector3>().To<FLU>();
            tfMsg.transforms[1].transform.rotation = quaternion;

            tfMsg.transforms[2].transform.translation = handPoseLeft.action.ReadValue<Vector3>().To<FLU>();
            tfMsg.transforms[2].transform.rotation = handRotationLeft.action.ReadValue<Quaternion>().To<FLU>();

            Pose rawRight = new Pose(handPoseRight.action.ReadValue<Vector3>(), handRotationRight.action.ReadValue<Quaternion>());
            if (rawRight.rotation.Equals(default))
                rawRight.rotation = Quaternion.identity;
            Pose virtualRight = UpdateRightHandConstraint(rawRight);

            tfMsg.transforms[3].transform.translation = virtualRight.position.To<FLU>();
            tfMsg.transforms[3].transform.rotation = virtualRight.rotation.To<FLU>();

            tfMsg.transforms[4].transform.translation = rawRight.position.To<FLU>();
            tfMsg.transforms[4].transform.rotation = rawRight.rotation.To<FLU>();

            // Unity defaults to a quaternion with all 0s if the headset/hands arent detected, if this happens we set the identity quaternion
            for(int i = 0; i < tfMsg.transforms.Length; i++)
                if (tfMsg.transforms[i].transform.rotation.From<FLU>().Equals(default))
                    tfMsg.transforms[i].transform.rotation.w = 1;

            if (_publishPoseStamped && EnsurePosePublishers())
            {
                headsetPoseMsg = new PoseStampedMsg { header = headsetHeader };
                leftHandMsg = new PoseStampedMsg { header = headsetHeader };
                rightHandMsg = new PoseStampedMsg { header = headsetHeader };
                headsetPoseMsg.pose.position = headsetPose.action.ReadValue<Vector3>().To<FLU>();
                headsetPoseMsg.pose.orientation = quaternion;
                _posePublisher.Send(headsetPoseMsg);
                leftHandMsg.pose.position = handPoseLeft.action.ReadValue<Vector3>().To<FLU>();
                leftHandMsg.pose.orientation = tfMsg.transforms[2].transform.rotation;
                rightHandMsg.pose.position = virtualRight.position.To<FLU>();
                rightHandMsg.pose.orientation = tfMsg.transforms[3].transform.rotation;
                var rightRawMsg = new PoseStampedMsg { header = headsetHeader };
                rightRawMsg.pose.position = rawRight.position.To<FLU>();
                rightRawMsg.pose.orientation = tfMsg.transforms[4].transform.rotation;
                _leftPosePublisher.Send(leftHandMsg);
                _rightPosePublisher.Send(rightHandMsg);
                _rightRawPosePublisher.Send(rightRawMsg);
            }

            if (_publishTf)
                _tfPublisher.Send(tfMsg);
            _constraintPublisher.Send(new StringMsg(RightHandConstraint.Mode.ToString()));
        }

        // Latches the selected mode and its axis on each clutch engage, then maps the real hand to the virtual one.
        Pose UpdateRightHandConstraint(Pose rawRight)
        {
            bool clutched = _clutch != null && _clutch.ReadValue<float>() > 0.5f;
            if (clutched && !_wasClutched)
                RightHandConstraint.Engage(rawRight, constraintMode, ConstraintAxis(constraintMode));
            _wasClutched = clutched;
            return RightHandConstraint.Apply(rawRight);
        }

        // The mode's axis in tracking space, or zero (motion locked) when the mode has none or its frame is missing.
        Vector3 ConstraintAxis(HandConstraintMode mode)
        {
            (string frame, Vector3 axisInFrame) = mode switch
            {
                HandConstraintMode.Push or HandConstraintMode.Turn => (endEffectorFrame, toolAxis),
                HandConstraintMode.XOnly => (commandFrame, new Vector3(1, 0, 0)),
                HandConstraintMode.YOnly => (commandFrame, new Vector3(0, 1, 0)),
                HandConstraintMode.ZOnly => (commandFrame, new Vector3(0, 0, 1)),
                _ => (null, Vector3.zero),
            };
            if (frame == null) return Vector3.zero;

            Transform frameTransform = FindTfFrame(frame);
            if (frameTransform == null)
            {
                Debug.LogWarning($"HeadsetPublisher: frame '{frame}' not in /tf, {mode} locks the hand until the next clutch");
                return Vector3.zero;
            }
            Vector3 axisInWorld = frameTransform.TransformDirection(FLU.ConvertToRUF(axisInFrame));
            return trackingSpace != null ? trackingSpace.InverseTransformDirection(axisInWorld) : axisInWorld;
        }

        /// <summary>The scene transform of a /tf frame, or null if the frame has not been received.</summary>
        public static Transform FindTfFrame(string frame)
        {
            TF2Stream stream = TF2System.GetOrCreateInstance().GetTransformStream(frame);
            return stream?.Parent != null && stream.GameObject != null ? stream.GameObject.transform : null;
        }

        bool EnsurePosePublishers()
        {
            if (_rightPosePublisher != null) return true;
            if (ros == null || ros.HasConnectionError || Time.unscaledTime < _nextPosePublishAttempt) return false;
            _nextPosePublishAttempt = Time.unscaledTime + 3f;
            try
            {
                if (_posePublisher == null)
                    _posePublisher = ros.Publish<PoseStampedMsg>(poseTopic + "/headset");
                if (_leftPosePublisher == null)
                    _leftPosePublisher = ros.Publish<PoseStampedMsg>(poseTopic + "/hand_left");
                if (_rightRawPosePublisher == null)
                    _rightRawPosePublisher = ros.Publish<PoseStampedMsg>(poseTopic + "/hand_right_raw");
                _rightPosePublisher = ros.Publish<PoseStampedMsg>(poseTopic + "/hand_right");
                return true;
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("Could not open pose publishing routes; retrying: " + e.Message);
                return false;
            }
        }

        public void OnDecimatorChange(float value)
        {
            _decimator = Mathf.Max(1, (int)value);
            if (decimatorText != null)
                decimatorText.text = "TF Decimator: " + _decimator;
        }
    }
}
