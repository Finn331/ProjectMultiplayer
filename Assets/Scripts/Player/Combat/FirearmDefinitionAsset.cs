using UnityEngine;

/// <summary>
/// Lightweight ScriptableObject wrapper placed under Assets/Resources/Firearms/ so each
/// KINEMATION firearm prefab (and its textures/animations) is loaded lazily on first equip
/// instead of blocking SasPlayerFusion2.prefab spawn on the main thread.
/// </summary>
[CreateAssetMenu(menuName = "Combat/Firearm Definition")]
public class FirearmDefinitionAsset : ScriptableObject
{
    public ItemType itemType;
    public string displayName;
    public GameObject weaponPrefab;
    public float damagePerShot = 25f;
    public float maxRange = 100f;
    public float gunshotPitch = 1f;
}
