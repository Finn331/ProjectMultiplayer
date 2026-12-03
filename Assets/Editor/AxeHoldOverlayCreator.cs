using UnityEditor;
using UnityEngine;

/// <summary>
/// Membuat overlay pose "memegang kapak" (A_Axe_Hold) untuk KINEMATION FPS Animation Framework.
///
/// Overlay ini disalin setelannya dari overlay ayunan yang sudah terbukti bekerja
/// (A_Axe_Swing): rigAsset dan mask diambil dari referensi asset itu sendiri supaya tidak ada
/// path yang ditebak, hanya klipnya yang diganti ke Axe_Hold_SAS.
///
/// Kenapa perlu: FPSControllerSettings_Generic.weaponPrefabs kosong, jadi KINEMATION tidak punya
/// slot Pose/Idle untuk kapak. Tanpa overlay pose, lengan memainkan pose idle tanpa senjata dan
/// tangan kiri tidak menyentuh gagang.
/// </summary>
public static class AxeHoldOverlayCreator
{
    private const string SwingAssetPath = "Assets/Resources/AxeSwing/A_Axe_Swing.asset";
    private const string HoldAssetPath = "Assets/Resources/AxeSwing/A_Axe_Hold.asset";
    private const string HoldClipPath = "Assets/Animations/Axe_Hold_SAS.anim";

    [MenuItem("Project Multiplayer/Create Axe Hold Overlay")]
    public static void Create()
    {
        Object swing = AssetDatabase.LoadAssetAtPath<Object>(SwingAssetPath);
        AnimationClip holdClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(HoldClipPath);
        if (swing == null || holdClip == null)
        {
            Debug.LogError("[AxeHoldOverlay] asset ayunan atau klip pose tidak ditemukan");
            return;
        }

        // ambil rigAsset & mask dari overlay ayunan (jangan menebak path)
        SerializedObject swingSo = new SerializedObject(swing);
        Object rig = swingSo.FindProperty("rigAsset").objectReferenceValue;
        Object mask = swingSo.FindProperty("mask").objectReferenceValue;
        bool additive = swingSo.FindProperty("isAdditive").boolValue;

        Object existing = AssetDatabase.LoadAssetAtPath<Object>(HoldAssetPath);
        if (existing != null)
        {
            AssetDatabase.DeleteAsset(HoldAssetPath);
        }

        ScriptableObject asset = ScriptableObject.CreateInstance(swing.GetType());
        AssetDatabase.CreateAsset(asset, HoldAssetPath);

        SerializedObject so = new SerializedObject(asset);
        so.FindProperty("rigAsset").objectReferenceValue = rig;
        so.FindProperty("clip").objectReferenceValue = holdClip;
        so.FindProperty("mask").objectReferenceValue = mask;
        so.FindProperty("isAdditive").boolValue = additive;
        so.ApplyModifiedPropertiesWithoutUndo();

        EditorUtility.SetDirty(asset);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log(string.Format("[AxeHoldOverlay] dibuat {0}: rig={1} clip={2} mask={3} additive={4}",
            HoldAssetPath,
            rig != null ? rig.name : "NULL",
            holdClip.name,
            mask != null ? mask.name : "NULL",
            additive));
    }
}
