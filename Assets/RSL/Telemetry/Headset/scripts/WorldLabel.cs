using TMPro;
using UnityEngine;

namespace RSL.Telemetry.Headset
{
    /// <summary>Small outlined 3D text labels that are turned to read from the head.</summary>
    public static class WorldLabel
    {
        public static TextMeshPro Create(Transform parent, string text, float fontSize)
        {
            var label = new GameObject(text).AddComponent<TextMeshPro>();
            label.transform.SetParent(parent, false);
            label.rectTransform.sizeDelta = new Vector2(0.3f, 0.05f);
            label.text = text;
            label.fontSize = fontSize;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.outlineWidth = 0.25f;
            label.outlineColor = Color.black;
            return label;
        }

        /// <summary>Places <paramref name="t"/> at <paramref name="position"/>, turned so its text reads from <paramref name="head"/>.</summary>
        public static void Face(Transform t, Vector3 position, Transform head)
        {
            t.SetPositionAndRotation(position, Quaternion.LookRotation(position - head.position, Vector3.up));
        }
    }
}
