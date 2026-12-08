using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace FoodIsekaiZ.Display
{
    // Gives a group of labels one font size: the largest size at which every label still fits its own box
    // on one line. Each label's auto size range (its min and max size) bounds the result; the label's
    // overflow setting still cuts off a text that does not fit even at the smallest size.
    // The size is measured rather than taken from TextMesh Pro's auto size, because auto size does not
    // run while the labels are hidden, and the result names are set before their panel appears.
    public static class SharedTextSize
    {
        // Sizes the first count labels together; missing labels are skipped.
        public static void Fit(IReadOnlyList<TMP_Text> labels, int count)
        {
            count = Mathf.Min(count, labels.Count);
            float size = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                TMP_Text label = labels[i];
                if (label == null) continue;
                size = Mathf.Min(size, LargestFittingSize(label));
            }

            if (size == float.MaxValue) return;
            for (int i = 0; i < count; i++)
            {
                TMP_Text label = labels[i];
                if (label == null) continue;
                label.enableAutoSizing = false;
                label.fontSize = size;
            }
        }

        // Text width and height grow in step with the font size, so one measurement at the largest size
        // tells how far it must shrink to fit the box.
        private static float LargestFittingSize(TMP_Text label)
        {
            float largest = label.fontSizeMax;
            float smallest = Mathf.Min(label.fontSizeMin, largest);
            label.enableAutoSizing = false;
            label.fontSize = largest;
            Vector2 needed = label.GetPreferredValues(label.text);
            Rect box = label.rectTransform.rect;
            Vector4 margin = label.margin;
            float width = box.width - margin.x - margin.z;
            float height = box.height - margin.y - margin.w;
            float scale = 1f;
            if (needed.x > 0f) scale = Mathf.Min(scale, width / needed.x);
            if (needed.y > 0f) scale = Mathf.Min(scale, height / needed.y);
            return Mathf.Clamp(largest * scale, smallest, largest);
        }
    }
}
