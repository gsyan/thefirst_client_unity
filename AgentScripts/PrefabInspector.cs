// Unity CLI(unity command script run)로 실행하는 프리팹 구조 조회 도구 — Assets 밖이라 게임 빌드/도메인 리로드에 영향 없음
// 예: unity command script run --file AgentScripts/PrefabInspector.cs --entry PrefabInspector.Dump --args '["Assets/Resources/Prefabs/UI/Popup/UIPopupShop.prefab", 4]'
using System.Text;
using UnityEditor;
using UnityEngine;

public static class PrefabInspector
{
    // 프리팹 하이어라키를 maxDepth까지 출력 — 활성 여부, 컴포넌트 목록, RectTransform 크기/위치/앵커
    public static string Dump(string prefabPath, int maxDepth)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
        var sb = new StringBuilder();
        DumpTransform(sb, root.transform, 0, maxDepth);
        PrefabUtility.UnloadPrefabContents(root);
        return sb.ToString();
    }

    // 프리팹 안 특정 컴포넌트의 오브젝트 참조 필드 값 출력 — 필드 연결 확인용(typeName은 클래스 이름)
    public static string Refs(string prefabPath, string typeName, string fieldsCsv)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
        var sb = new StringBuilder();
        foreach (Component c in root.GetComponentsInChildren<Component>(true))
        {
            if (c == null || c.GetType().Name != typeName) continue;
            sb.AppendLine($"{GetPath(c.transform)} ({typeName})");
            var so = new SerializedObject(c);
            foreach (string field in fieldsCsv.Split(','))
            {
                SerializedProperty prop = so.FindProperty(field.Trim());
                if (prop == null)
                {
                    sb.AppendLine($"  {field} = (필드 없음)");
                    continue;
                }
                Object value = prop.propertyType == SerializedPropertyType.ObjectReference ? prop.objectReferenceValue : null;
                string valueText = prop.propertyType == SerializedPropertyType.ObjectReference ? (value == null ? "NULL" : value.name) : prop.propertyType.ToString();
                sb.AppendLine($"  {field} = {valueText}");
            }
        }
        PrefabUtility.UnloadPrefabContents(root);
        return sb.ToString();
    }

    private static void DumpTransform(StringBuilder sb, Transform t, int depth, int maxDepth)
    {
        RectTransform rt = t as RectTransform;
        string rectText = rt != null ? $" size={rt.rect.size} anchored={rt.anchoredPosition} anchorMin={rt.anchorMin} anchorMax={rt.anchorMax} pivot={rt.pivot}" : "";
        var compNames = new StringBuilder();
        foreach (Component c in t.GetComponents<Component>())
        {
            if (c == null || c is Transform) continue;
            compNames.Append(c.GetType().Name).Append(',');
        }
        string activeText = t.gameObject.activeSelf ? "on" : "off";
        sb.AppendLine($"{new string(' ', depth * 2)}{t.name} [{activeText}] ({compNames}){rectText}");
        if (depth >= maxDepth) return;
        for (int i = 0; i < t.childCount; i++)
            DumpTransform(sb, t.GetChild(i), depth + 1, maxDepth);
    }

    private static string GetPath(Transform t)
    {
        string path = t.name;
        while (t.parent != null)
        {
            t = t.parent;
            path = t.name + "/" + path;
        }
        return path;
    }
}
