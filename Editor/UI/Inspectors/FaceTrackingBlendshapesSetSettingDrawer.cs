using MitarashiDango.FacialExpressionController;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace MitarashiDango.FacialExpressionController.Editor
{
    [CustomPropertyDrawer(typeof(FaceTrackingBlendshapesSetSetting))]
    public class FaceTrackingBlendshapesSetSettingDrawer : PropertyDrawer
    {
        public override VisualElement CreatePropertyGUI(SerializedProperty property)
        {
            var root = new VisualElement();

            root.Add(new PropertyField(property.FindPropertyRelative("blendshapesSetName"), "セット名"));
            root.Add(CreateWeightSlider(property.FindPropertyRelative("neutralWeight"), "表情なしのウェイト"));
            root.Add(CreateWeightSlider(property.FindPropertyRelative("expressionWeight"), "表情適用中のウェイト"));

            return root;
        }

        // Range 属性を付けたフィールドは PropertyField に渡したラベルではなくフィールド名で表示されるため、スライダーを直接作る
        private static Slider CreateWeightSlider(SerializedProperty weightProp, string label)
        {
            var slider = new Slider(label, 0f, 1f)
            {
                bindingPath = weightProp.propertyPath,
                showInputField = true,
            };
            slider.AddToClassList(BaseField<float>.alignedFieldUssClassName);
            return slider;
        }
    }
}
