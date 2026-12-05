using Rule = UIConditional.Rule;
using System.Collections.Generic;
using System;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using static PaginatedUIEditor;
using static SegmentedUIEditor;
[System.Serializable]
public struct Optional<T>
{
    [UIHidden]
    public bool Enabled;
    public T Value;

    public Optional(T value)
    {
        Enabled = true;
        Value = value;
    }
}

#if UNITY_EDITOR

[CustomPropertyDrawer(typeof(Optional<>))]
public class OptionalPropertyDrawer : PropertyDrawer {
    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label) {
        EditorGUI.BeginProperty(position, label, property);

        // Get the 'Enabled' and 'Value' properties
        SerializedProperty enabledProperty = property.FindPropertyRelative("Enabled");
        SerializedProperty valueProperty = property.FindPropertyRelative("Value");

        // Calculate rects for drawing
        Rect toggleRect = new Rect(position.x, position.y, 15f, position.height);
        Rect labelRect = new Rect(position.x + 15f, position.y, EditorGUIUtility.labelWidth - 15f, position.height);
        Rect valueRect = new Rect(position.x + EditorGUIUtility.labelWidth, position.y, position.width - EditorGUIUtility.labelWidth, position.height);

        // Draw the toggle and label
        enabledProperty.boolValue = EditorGUI.Toggle(toggleRect, enabledProperty.boolValue);
        EditorGUI.LabelField(labelRect, label);

        // Draw the value field, potentially disabled
        using (new EditorGUI.DisabledScope(!enabledProperty.boolValue)) {
            EditorGUI.PropertyField(valueRect, valueProperty, GUIContent.none);
        }

        EditorGUI.EndProperty();
    }

    public override float GetPropertyHeight(SerializedProperty property, GUIContent label) {
        // Ensure proper height for nested types if necessary
        return EditorGUI.GetPropertyHeight(property.FindPropertyRelative("Value"));
    }
}
#endif


public class PageOptionalSerializer : PaginatedUIEditor.IConverter {
    public bool CanConvert(Type type) {
        return type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Optional<>);
    }

    public void Serialize(GameObject page, GameObject parent, FieldInfo field, object value, ParentUpdate OnUpdate, Rule rule, HashSet<string> displayFlags) {
        FieldInfo enabledField = value.GetType().GetField("Enabled");
        FieldInfo valueField = value.GetType().GetField("Value");
        bool enabled = (bool)enabledField.GetValue(value);
        Toggle toggleField = UnityEngine.Object.Instantiate(Resources.Load<GameObject>("Prefabs/PaginatedUI/Bool_Input"), parent.transform).GetComponent<Toggle>();
        toggleField.isOn = enabled;
        toggleField.interactable = rule != Rule.Disable;
        toggleField.onValueChanged.AddListener(nState => {
            if (nState == enabled) return;
            UpdateOptional((ref object optional) => {
                enabledField.SetValue(optional, nState);
                if (nState && valueField.FieldType == typeof(string) && valueField.GetValue(optional) == null)
                    valueField.SetValue(optional, string.Empty);
            });
            enabled = nState;

            if (enabled) SerializeOptionalPage();
            else ReleaseOptionalPage();
        });
        if (enabled) SerializeOptionalPage();

        void UpdateOptional(ChildUpdate edit) => OnUpdate((ref object owner) => {
            value = field.GetValue(owner);
            edit(ref value);
            field.SetValue(owner, value);
        });

        void SerializeOptionalPage() {
            Button PaginateButton = parent.AddComponent<Button>();
            PaginateButton.onClick.AddListener(() => {
                GameObject newPage = UnityEngine.Object.Instantiate(Resources.Load<GameObject>("Prefabs/PaginatedUI/Page"), page.transform.parent);
                Button ReturnButton = GetPageReturn(newPage).GetComponent<Button>();
                page.SetActive(false);

                ReturnButton.onClick.AddListener(() => {
                    GameObject.Destroy(newPage);
                    page.SetActive(true);
                });

                CreatePageDisplay(value, newPage, UpdateOptional, rule, displayFlags);
            });
        }

        void ReleaseOptionalPage() {
            if (parent.TryGetComponent(typeof(Button), out Component PaginateButton)) {
                GameObject.Destroy(PaginateButton);
            }
        }
    }
}


public class SegmentOptionalSerializer : SegmentedUIEditor.IConverter {
    public bool CanConvert(Type iType, Type fType) { return iType.IsGenericType && iType.GetGenericTypeDefinition() == typeof(Optional<>); }

    public void Serialize(GameObject parent, FieldInfo field, object value, ParentUpdate OnUpdate, Rule rule, HashSet<string> displayFlags) {
        FieldInfo enabledField = value.GetType().GetField("Enabled");
        FieldInfo valueField = value.GetType().GetField("Value");
        bool enabled = (bool)enabledField.GetValue(value);
        Toggle toggleField = UnityEngine.Object.Instantiate(Resources.Load<GameObject>("Prefabs/SegmentedUI/Bool_Input"), parent.transform.GetChild(0)).GetComponent<Toggle>();
        toggleField.isOn = enabled;
        toggleField.interactable = rule != Rule.Disable;
        toggleField.onValueChanged.AddListener(nState => {
            if (nState == enabled) return;
            UpdateOptional((ref object optional) => {
                enabledField.SetValue(optional, nState);
                if (nState && valueField.FieldType == typeof(string) && valueField.GetValue(optional) == null)
                    valueField.SetValue(optional, string.Empty);
            });
            enabled = nState;

            if (enabled) CreateOptionDisplay(value, parent, UpdateOptional, rule, displayFlags);
            else ReleaseDisplay(parent);
            SegmentedUIEditor.ForceLayoutRefresh(parent.transform);
        });

        if (enabled) CreateOptionDisplay(value, parent, UpdateOptional, rule, displayFlags);

        void UpdateOptional(ChildUpdate edit) => OnUpdate((ref object owner) => {
            value = field.GetValue(owner);
            edit(ref value);
            field.SetValue(owner, value);
        });
    }

    public void Deserialize(ref object destination, ref object source) { //Default Behavior
        SupplementTree(ref destination, ref source);
    }
}
