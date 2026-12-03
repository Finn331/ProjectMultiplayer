using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Bakes clean unarmed crouch AnimationClips for the Generic KINEMATION SAS rig by keeping
/// lower-body + torso crouch locomotion from C_Rifle_Crouch_* clips while replacing left/right
/// shoulder, arm, hand, and finger curves with the relaxed unarmed arm pose from Unarmed_Idle.
/// Assigns all baked clips as overrides in FPSAnimator_Unarmed_Generic.overrideController so
/// crouching while holding the Axe (1H) or unarmed/tools never shows the two-handed rifle crouch pose.
/// </summary>
public static class UnarmedCrouchClipBaker
{
    private const string UnarmedOverrideControllerPath =
        "Assets/KINEMATION/scriptable-animation-system-main/Assets/Demo/Prefabs/Fists/FPSAnimator_Unarmed_Generic.overrideController";
    private const string UnarmedIdleClipPath =
        "Assets/KINEMATION/scriptable-animation-system-main/Assets/Demo/Animations/Locomotion/Generic/Unarmed/UnarmedLocomotion/Unarmed_Idle.anim";
    private const string OutputFolder = "Assets/Animations/UnarmedCrouch";

    [MenuItem("Tools/Player/Bake Unarmed Crouch Clips")]
    public static void BakeUnarmedCrouchClips()
    {
        AnimatorOverrideController aoc = AssetDatabase.LoadAssetAtPath<AnimatorOverrideController>(UnarmedOverrideControllerPath);
        AnimationClip unarmedIdle = AssetDatabase.LoadAssetAtPath<AnimationClip>(UnarmedIdleClipPath);

        if (aoc == null || unarmedIdle == null)
        {
            Debug.LogError("[UnarmedCrouchClipBaker] Missing FPSAnimator_Unarmed_Generic.overrideController or Unarmed_Idle.anim.");
            return;
        }

        EnsureFolderExists(OutputFolder);

        // Extract relaxed unarmed arm + hand + finger + IK hand curves from Unarmed_Idle
        EditorCurveBinding[] unarmedBindings = AnimationUtility.GetCurveBindings(unarmedIdle);
        List<(EditorCurveBinding binding, AnimationCurve curve)> unarmedArmCurves = new List<(EditorCurveBinding, AnimationCurve)>();
        foreach (EditorCurveBinding b in unarmedBindings)
        {
            if (IsArmOrHandCurve(b.path))
            {
                AnimationCurve c = AnimationUtility.GetEditorCurve(unarmedIdle, b);
                if (c != null)
                {
                    unarmedArmCurves.Add((b, c));
                }
            }
        }

        var overrides = new List<KeyValuePair<AnimationClip, AnimationClip>>();
        aoc.GetOverrides(overrides);

        int bakedCount = 0;
        for (int i = 0; i < overrides.Count; i++)
        {
            AnimationClip original = overrides[i].Key;
            if (original == null) continue;

            string lower = original.name.ToLowerInvariant();
            bool isCrouchClip = lower.Contains("crouch") && !lower.Contains("prone");
            if (!isCrouchClip) continue;

            AnimationClip baked = BakeSingleClip(original, unarmedIdle.length, unarmedArmCurves);
            string targetName = "Unarmed_" + original.name.Replace("C_Rifle_", "").Replace("C_", "");
            baked.name = targetName;
            string assetPath = $"{OutputFolder}/{targetName}.anim";

            AnimationClip existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(assetPath);
            if (existing != null)
            {
                EditorUtility.CopySerialized(baked, existing);
                existing.name = targetName;
                Object.DestroyImmediate(baked);
                EditorUtility.SetDirty(existing);
                overrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(original, existing);
            }
            else
            {
                AssetDatabase.CreateAsset(baked, assetPath);
                overrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(original, baked);
            }

            bakedCount++;
        }

        aoc.ApplyOverrides(overrides);
        EditorUtility.SetDirty(aoc);
        AssetDatabase.SaveAssets();
        Debug.Log($"[UnarmedCrouchClipBaker] Baked and assigned {bakedCount} Unarmed Crouch clips into {UnarmedOverrideControllerPath}.");
    }

    private static AnimationClip BakeSingleClip(
        AnimationClip source,
        float unarmedDuration,
        List<(EditorCurveBinding binding, AnimationCurve curve)> unarmedArmCurves)
    {
        AnimationClip dst = new AnimationClip
        {
            frameRate = source.frameRate > 0f ? source.frameRate : 30f,
            wrapMode = source.wrapMode
        };

        AnimationClipSettings srcSettings = AnimationUtility.GetAnimationClipSettings(source);
        AnimationUtility.SetAnimationClipSettings(dst, srcSettings);

        float duration = Mathf.Max(0.05f, source.length);

        // 1. Copy all non-arm curves decimated cleanly (12 Hz + constant-curve collapse to 2 keys)
        // so YAML .anim files stay ~150 KB instead of 6-8 MB (prevents main-thread stall on Fusion spawn).
        EditorCurveBinding[] srcBindings = AnimationUtility.GetCurveBindings(source);
        int bodySamples = Mathf.Clamp(Mathf.CeilToInt(duration * 12f), 2, 24);
        foreach (EditorCurveBinding b in srcBindings)
        {
            if (IsArmOrHandCurve(b.path))
            {
                continue;
            }

            AnimationCurve curve = AnimationUtility.GetEditorCurve(source, b);
            if (curve != null)
            {
                AnimationCurve compact = CompactCurve(curve, duration, bodySamples, 0.0008f);
                AnimationUtility.SetEditorCurve(dst, b, compact);
            }
        }

        // 2. Write relaxed unarmed arm/hand/finger curves (2 keys for static pose, max 8 keys if breathing)
        int armSamples = source.isLooping ? 6 : 2;
        foreach (var entry in unarmedArmCurves)
        {
            float firstVal = entry.curve.Evaluate(0f);
            bool isConstant = true;
            if (source.isLooping)
            {
                for (int s = 1; s <= armSamples; s++)
                {
                    float srcT = ((float)s / armSamples) * Mathf.Max(0.01f, unarmedDuration);
                    if (Mathf.Abs(entry.curve.Evaluate(srcT) - firstVal) > 0.0015f)
                    {
                        isConstant = false;
                        break;
                    }
                }
            }

            AnimationCurve resampled;
            if (isConstant)
            {
                resampled = AnimationCurve.Linear(0f, firstVal, duration, firstVal);
            }
            else
            {
                Keyframe[] keys = new Keyframe[armSamples + 1];
                for (int s = 0; s <= armSamples; s++)
                {
                    float normT = (float)s / armSamples;
                    float srcT = normT * Mathf.Max(0.01f, unarmedDuration);
                    keys[s] = new Keyframe(normT * duration, entry.curve.Evaluate(srcT));
                }
                resampled = new AnimationCurve(keys);
                for (int k = 0; k < resampled.length; k++)
                {
                    AnimationUtility.SetKeyLeftTangentMode(resampled, k, AnimationUtility.TangentMode.Auto);
                    AnimationUtility.SetKeyRightTangentMode(resampled, k, AnimationUtility.TangentMode.Auto);
                }
            }

            AnimationUtility.SetEditorCurve(dst, entry.binding, resampled);
        }

        // Preserve animation events if any
        AnimationEvent[] events = AnimationUtility.GetAnimationEvents(source);
        if (events != null && events.Length > 0)
        {
            AnimationUtility.SetAnimationEvents(dst, events);
        }

        return dst;
    }

    private static AnimationCurve CompactCurve(AnimationCurve source, float duration, int samples, float tolerance)
    {
        float v0 = source.Evaluate(0f);
        bool allFlat = true;
        for (int i = 1; i <= samples; i++)
        {
            float t = ((float)i / samples) * duration;
            if (Mathf.Abs(source.Evaluate(t) - v0) > tolerance)
            {
                allFlat = false;
                break;
            }
        }

        if (allFlat)
        {
            return AnimationCurve.Linear(0f, v0, duration, v0);
        }

        Keyframe[] keys = new Keyframe[samples + 1];
        for (int i = 0; i <= samples; i++)
        {
            float t = ((float)i / samples) * duration;
            keys[i] = new Keyframe(t, source.Evaluate(t));
        }

        AnimationCurve compact = new AnimationCurve(keys);
        for (int k = 0; k < compact.length; k++)
        {
            AnimationUtility.SetKeyLeftTangentMode(compact, k, AnimationUtility.TangentMode.Auto);
            AnimationUtility.SetKeyRightTangentMode(compact, k, AnimationUtility.TangentMode.Auto);
        }
        return compact;
    }

    private static bool IsArmOrHandCurve(string bonePath)
    {
        if (string.IsNullOrEmpty(bonePath)) return false;
        return bonePath.Contains("Left_Shoulder")
            || bonePath.Contains("Right_Shoulder")
            || bonePath.Contains("IK LeftHand")
            || bonePath.Contains("IK RightHand")
            || bonePath.Contains("IK WeaponBone");
    }

    private static void EnsureFolderExists(string assetFolderPath)
    {
        string normalized = assetFolderPath.Replace('\\', '/').TrimEnd('/');
        if (AssetDatabase.IsValidFolder(normalized)) return;

        string parent = Path.GetDirectoryName(normalized).Replace('\\', '/');
        string leaf = Path.GetFileName(normalized);
        EnsureFolderExists(parent);
        AssetDatabase.CreateFolder(parent, leaf);
    }
}
