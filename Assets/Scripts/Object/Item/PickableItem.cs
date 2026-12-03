using UnityEngine;

public enum ItemType
{
    Wood,
    Stone,
    Food,
    Axe,
    HealthConsumable,
    HungerConsumable,
    ThirstConsumable,
    Fiber,
    Cloth,
    Bandage,
    CraftingTable,
    Campfire,
    StorageChest,
    RawChicken,
    CookedChicken,
    RawFish,
    CookedFish,
    Iron,
    CookingPot,
    IronIngot,
    Furnace,
    Ash,
    Fertilizer,
    WallItem,
    FloorItem,
    RoofItem,
    DoorItem,
    RawMeat,
    CookedMeat,
    // === Senjata tambahan untuk PlayerClassSystem (Hunter) ===
    // Disimpan di akhir agar tidak menggeser index item existing
    // (ScriptableObject & SaveData serial pakai index → tambah di akhir = non-breaking).
    Bow,
    Spear,
    // === Firearms KINEMATION SAS (disimpan di akhir = non-breaking) ===
    FirearmMk23Mod0,
    FirearmAK12,
    FirearmAK74N,
    FirearmMk18,
    FirearmFAL
}

public class PickableItem : MonoBehaviour
{
    public ItemType itemType;
    public string itemName;
    public int amount = 1;

    private void OnValidate()
    {
        if (string.IsNullOrWhiteSpace(itemName))
        {
            itemName = itemType.ToString();
        }

        if (amount < 1)
        {
            amount = 1;
        }
    }
}
