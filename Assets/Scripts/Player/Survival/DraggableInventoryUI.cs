using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class DraggableInventoryUI : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private PlayerInventory inventory;
    [SerializeField] private ItemIconDatabase iconDatabase;
    [SerializeField] private MobileHotbarUI hotbarUI;
    [SerializeField] private NetworkInventoryBridge networkBridge;

    [Header("Settings")]
    [SerializeField] private int maxSlots = 12;

    private readonly List<InventorySlotData> slotDataList = new List<InventorySlotData>();
    private bool initialized;
    private GameObject draggedIcon;
    private Image draggedImage;
    private ItemType? draggedItemType;
    private int draggedFromSlotIndex = -1;
    private bool isDraggingFromHotbar;

    /// <summary>
    /// Root grid inventory yang DIBUAT saat runtime. Disimpan supaya ikut hancur bersama komponen ini;
    /// tanpa ini grid (yang di-parent ke Canvas scene, bukan ke GameObject ini) tertinggal sebagai UI
    /// yatim saat owner-nya dihancurkan — mis. player sementara di scene menu.
    /// </summary>
    private GameObject runtimeInventoryGridRoot;

    private class InventorySlotData
    {
        public GameObject slotObject;
        public Image itemIcon;
        public TextMeshProUGUI amountText;
        public int slotIndex = -1;
        public ItemType? itemType;
    }

    private void Awake()
    {
        if (inventory == null)
        {
            inventory = GetComponent<PlayerInventory>();
        }
        if (hotbarUI == null)
        {
            hotbarUI = GetComponent<MobileHotbarUI>();
        }
        if (networkBridge == null)
        {
            networkBridge = GetComponent<NetworkInventoryBridge>();
        }
    }

    private void Start()
    {
        if (Application.isPlaying && !HasLocalInventoryAuthority())
        {
            enabled = false;
            return;
        }

        SetupSlots();
        if (inventory != null)
        {
            inventory.InventoryChanged += RefreshUI;
        }
        SetupHotbarDrag();
        RefreshUI();
    }

    private bool HasLocalInventoryAuthority()
    {
        var fusionObject = GetComponent<Fusion.NetworkObject>();
        if (fusionObject != null && fusionObject.IsValid)
        {
            return fusionObject.HasStateAuthority;
        }

        Unity.Netcode.NetworkObject networkObject = GetComponent<Unity.Netcode.NetworkObject>();
        if (networkObject != null && Unity.Netcode.NetworkManager.Singleton != null && Unity.Netcode.NetworkManager.Singleton.IsListening)
        {
            if (!networkObject.IsSpawned) return false;
            return networkObject.IsOwner;
        }
        else if (networkBridge != null && networkBridge.UseNetworkedInventory)
        {
            return networkBridge.HasInputAuthority;
        }

        return true;
    }

    private void OnDestroy()
    {
        if (inventory != null)
        {
            inventory.InventoryChanged -= RefreshUI;
        }

        if (hotbarUI != null)
        {
            hotbarUI.OnSlotDragStart -= OnHotbarDragStart;
            hotbarUI.OnSlotDragEnd -= OnHotbarDragEnd;
        }

        this.DestroyRuntimeInventoryGrid();
    }

    /// <summary>
    /// Hancurkan grid inventory hasil pembuatan runtime. Aman dipanggil berkali-kali; slot yang
    /// di-author di scene tidak tersentuh karena tidak pernah dicatat di runtimeInventoryGridRoot.
    /// </summary>
    private void DestroyRuntimeInventoryGrid()
    {
        if (runtimeInventoryGridRoot == null)
        {
            return;
        }

        if (Application.isPlaying)
        {
            Destroy(runtimeInventoryGridRoot);
        }
        else
        {
            DestroyImmediate(runtimeInventoryGridRoot);
        }

        runtimeInventoryGridRoot = null;
    }

    private void Update()
    {
        // Self-heal: saat Start, panel PlayerInventoryUI (Canvas/panel player) bisa belum
        // ada sehingga grid kosong. Coba setup ulang tiap frame ringan sampai terisi.
        // Juga rebuild jika slot GO sudah di-destroy (panel dibuat ulang PlayerInventoryUI).
        bool slotsValid = initialized
            && slotDataList.Count > 0
            && slotDataList[0].slotObject != null;
        if (!slotsValid)
        {
            initialized = false;
            SetupSlots();
        }

        // Self-heal drag wiring: Start bisa berjalan sebelum player spawned (enabled=false
        // → Start tidak pernah dipanggil ulang), sehingga OnSlotDragStart/End tidak
        // pernah ter-subscribe dan drag hotbar tidak pernah sampai ke sini.
        // Re-subscribe tiap frame ringan (idempotent: -= sebelum +=).
        if (hotbarUI == null)
        {
            hotbarUI = GetComponent<MobileHotbarUI>();
        }

        if (hotbarUI != null)
        {
            SetupHotbarDrag();
        }

        if (draggedIcon != null)
        {
            draggedIcon.transform.position = Input.mousePosition;
        }
    }

    private void SetupSlots()
    {
        if (initialized)
        {
            return;
        }

        // Icon DB opsional (sama seperti MobileHotbarUI): grid tetap dibangun tanpa ikon.
        if (iconDatabase == null)
        {
            iconDatabase = Resources.Load<ItemIconDatabase>("ItemIconDB");
            if (iconDatabase == null)
            {
                ItemIconDatabase[] dbs = Resources.FindObjectsOfTypeAll<ItemIconDatabase>();
                if (dbs != null && dbs.Length > 0)
                {
                    iconDatabase = dbs[0];
                }
            }
        }

        slotDataList.Clear();

        Transform itemsTransform = FindItemsTransform();
        if (itemsTransform != null)
        {
            // PlayerInventoryUI membuat label teks bernama "Items" di panelnya — bukan grid.
            // Hanya pakai "Items" yang punya child Slot_N (grid sungguhan); label menyebabkan
            // SetupSlots "sukses" dengan 0 slot dan drag drop tidak pernah bekerja.
            bool hasSlots = false;
            for (int i = 0; i < 32; i++)
            {
                if (FindDeepChild(itemsTransform, $"Slot_{i}") != null)
                {
                    hasSlots = true;
                    break;
                }
            }

            if (!hasSlots)
            {
                itemsTransform = null;
            }
        }

        if (itemsTransform == null)
        {
            // Scene ini tidak punya struktur "Inventory UI/Items/Slot_N" (hanya Gameplay
            // yang dibuat manual). Tanpa grid, drag hotbar → inventory tidak pernah
            // bisa karena GetInventorySlotFromMouse tidak menemukan Slot_N. Bangun grid
            // runtime sebagai drop target.
            itemsTransform = CreateRuntimeGrid();
        }

        if (itemsTransform == null)
        {
            return;
        }

        int slotLimit = inventory != null ? Mathf.Min(maxSlots, inventory.InventorySlotCount) : maxSlots;
        for (int i = 0; i < slotLimit; i++)
        {
            string slotName = $"Slot_{i}";
            Transform slotTransform = FindDeepChild(itemsTransform, slotName);
            if (slotTransform == null)
            {
                continue;
            }

            InventorySlotData slotData = new InventorySlotData
            {
                slotObject = slotTransform.gameObject,
                slotIndex = i
            };

            Transform iconTransform = FindDeepChild(slotTransform, "ItemIcon");
            if (iconTransform != null)
            {
                slotData.itemIcon = iconTransform.GetComponent<Image>();

                Transform countTransform = FindDeepChild(iconTransform, "CountTextInventory");
                if (countTransform != null)
                {
                    slotData.amountText = countTransform.GetComponent<TextMeshProUGUI>();
                    if (slotData.amountText != null)
                    {
                        slotData.amountText.text = string.Empty;
                        slotData.amountText.gameObject.SetActive(false);
                    }
                }
            }

            if (slotData.itemIcon != null)
            {
                slotData.itemIcon.enabled = false;
            }

            AddDragEvents(slotData);
            slotDataList.Add(slotData);
        }

        // Tandai siap hanya jika benar-benar ada slot ter-wire; kalau 0 (mis. label
        // "Items" palsu / grid belum terbentuk), self-heal Update akan mencoba lagi.
        initialized = slotDataList.Count > 0;
    }

    private void AddDragEvents(InventorySlotData slotData)
    {
        if (slotData.slotObject == null)
        {
            return;
        }

        EventTrigger trigger = slotData.slotObject.GetComponent<EventTrigger>();
        if (trigger == null)
        {
            trigger = slotData.slotObject.AddComponent<EventTrigger>();
        }

        EventTrigger.Entry pointerDown = new EventTrigger.Entry { eventID = EventTriggerType.PointerDown };
        pointerDown.callback.AddListener(_ => OnSlotPointerDown(slotData));
        trigger.triggers.Add(pointerDown);

        EventTrigger.Entry pointerUp = new EventTrigger.Entry { eventID = EventTriggerType.PointerUp };
        pointerUp.callback.AddListener(_ => OnSlotPointerUp(slotData));
        trigger.triggers.Add(pointerUp);
    }

    private void OnSlotPointerDown(InventorySlotData slotData)
    {
        if (slotData.itemType == null || slotData.itemIcon == null)
        {
            return;
        }

        draggedItemType = slotData.itemType;
        draggedFromSlotIndex = slotData.slotIndex;
        isDraggingFromHotbar = false;
        CreateDraggedIcon(slotData.itemIcon.sprite);
    }

    private void OnSlotPointerUp(InventorySlotData slotData)
    {
        if (draggedItemType == null || isDraggingFromHotbar || draggedFromSlotIndex < 0)
        {
            return;
        }

        bool handled = TryMoveToHotbar(draggedFromSlotIndex);
        if (!handled)
        {
            int targetInventorySlot = GetInventorySlotFromMouse();
            if (targetInventorySlot >= 0 && inventory != null)
            {
                handled = networkBridge != null && networkBridge.UseNetworkedInventory
                    ? networkBridge.TryRequestMoveSlot(draggedFromSlotIndex, targetInventorySlot)
                    : inventory.MoveOrSwapSlot(draggedFromSlotIndex, targetInventorySlot);
            }
        }

        DestroyDraggedIcon();
        draggedItemType = null;
        draggedFromSlotIndex = -1;
        if (handled)
        {
            RefreshUI();
        }
    }

    private int GetInventorySlotFromMouse()
    {
        if (EventSystem.current == null)
        {
            return -1;
        }

        PointerEventData pointerData = new PointerEventData(EventSystem.current)
        {
            position = Input.mousePosition
        };

        List<RaycastResult> results = new List<RaycastResult>();
        EventSystem.current.RaycastAll(pointerData, results);

        foreach (RaycastResult result in results)
        {
            if (result.gameObject == null)
            {
                continue;
            }

            Transform current = result.gameObject.transform;
            while (current != null && !current.name.StartsWith("Slot_"))
            {
                current = current.parent;
            }

            if (current == null)
            {
                continue;
            }

            Transform parent = current.parent;
            while (parent != null)
            {
                if (parent.name == "Items")
                {
                    Transform grandParent = parent.parent;
                    if (grandParent != null && grandParent.name.Contains("Inventory"))
                    {
                        return GetSlotIndexFromName(current.name);
                    }
                    break;
                }
                parent = parent.parent;
            }
        }

        return -1;
    }

    private int GetSlotIndexFromName(string name)
    {
        if (!name.StartsWith("Slot_"))
        {
            return -1;
        }

        return int.TryParse(name.Substring(5), out int index) ? index : -1;
    }

    private bool TryMoveToHotbar(int sourceInventorySlot)
    {
        if (draggedItemType == null || hotbarUI == null)
        {
            return false;
        }

        if (EventSystem.current == null)
        {
            return false;
        }

        PointerEventData pointerData = new PointerEventData(EventSystem.current)
        {
            position = Input.mousePosition
        };

        List<RaycastResult> results = new List<RaycastResult>();
        EventSystem.current.RaycastAll(pointerData, results);

        foreach (RaycastResult result in results)
        {
            if (result.gameObject == null)
            {
                continue;
            }

            Button button = result.gameObject.GetComponentInParent<Button>();
            if (button == null)
            {
                continue;
            }

            int hotbarSlotIndex = hotbarUI.GetSlotIndex(button);
            if (hotbarSlotIndex >= 0)
            {
                return hotbarUI.AssignInventorySlotToHotbar(sourceInventorySlot, hotbarSlotIndex);
            }
        }

        return false;
    }

    private void CreateDraggedIcon(Sprite sprite)
    {
        if (draggedIcon != null)
        {
            DestroyDraggedIcon();
        }

        if (sprite == null)
        {
            // Tetap izinkan drag logic berjalan untuk item tanpa icon.
            return;
        }

        Canvas canvas = FindAnyObjectByType<Canvas>();
        if (canvas == null)
        {
            return;
        }

        draggedIcon = new GameObject("Dragged Icon", typeof(RectTransform), typeof(Image));
        draggedIcon.transform.SetParent(canvas.transform, false);
        draggedIcon.transform.SetAsLastSibling();

        RectTransform rect = draggedIcon.GetComponent<RectTransform>();
        rect.sizeDelta = new Vector2(50f, 50f);
        rect.pivot = new Vector2(0.5f, 0.5f);

        draggedImage = draggedIcon.GetComponent<Image>();
        draggedImage.sprite = sprite;
        draggedImage.preserveAspect = true;
    }

    private void DestroyDraggedIcon()
    {
        if (draggedIcon != null)
        {
            Destroy(draggedIcon);
            draggedIcon = null;
            draggedImage = null;
        }
    }

    private void RefreshUI()
    {
        if (!initialized || slotDataList.Count == 0 || inventory == null)
        {
            return;
        }

        for (int i = 0; i < slotDataList.Count; i++)
        {
            InventorySlotData slotData = slotDataList[i];
            if (slotData.itemIcon == null)
            {
                continue;
            }

            ItemType? itemType = inventory.GetSlotItemType(i);
            int amount = inventory.GetSlotAmount(i);
            if (itemType != null && amount > 0)
            {
                Sprite icon = iconDatabase != null ? iconDatabase.GetIcon(itemType.Value) : null;
                slotData.itemIcon.sprite = icon;
                slotData.itemIcon.enabled = icon != null;
                slotData.itemType = itemType;

                if (slotData.amountText != null)
                {
                    slotData.amountText.text = amount.ToString();
                    slotData.amountText.gameObject.SetActive(true);
                }
            }
            else
            {
                slotData.itemIcon.sprite = null;
                slotData.itemIcon.enabled = false;
                slotData.itemType = null;

                if (slotData.amountText != null)
                {
                    slotData.amountText.text = string.Empty;
                    slotData.amountText.gameObject.SetActive(false);
                }
            }
        }
    }

    private void SetupHotbarDrag()
    {
        if (hotbarUI == null)
        {
            hotbarUI = GetComponent<MobileHotbarUI>();
        }

        if (hotbarUI == null)
        {
            hotbarUI = FindAnyObjectByType<MobileHotbarUI>();
        }

        if (hotbarUI == null)
        {
            return;
        }

        hotbarUI.OnSlotDragStart -= OnHotbarDragStart;
        hotbarUI.OnSlotDragEnd -= OnHotbarDragEnd;
        hotbarUI.OnSlotDragStart += OnHotbarDragStart;
        hotbarUI.OnSlotDragEnd += OnHotbarDragEnd;
    }

    private void OnHotbarDragStart(int slotIndex, ItemType itemType)
    {
        draggedItemType = itemType;
        draggedFromSlotIndex = slotIndex;
        isDraggingFromHotbar = true;
        CreateDraggedIcon(iconDatabase != null ? iconDatabase.GetIcon(itemType) : null);
    }

    private void OnHotbarDragEnd(ItemType itemType, int sourceHotbarSlot)
    {
        if (draggedItemType == null || hotbarUI == null || sourceHotbarSlot < 0)
        {
            return;
        }

        bool handled = TrySwapHotbarSlots(sourceHotbarSlot);
        if (!handled)
        {
            int inventoryTarget = GetInventorySlotFromMouse();
            if (inventoryTarget >= 0)
            {
                handled = hotbarUI.MoveHotbarSlotToInventory(sourceHotbarSlot, inventoryTarget);
            }
        }

        DestroyDraggedIcon();
        draggedItemType = null;
        isDraggingFromHotbar = false;
        draggedFromSlotIndex = -1;
        if (handled)
        {
            RefreshUI();
        }
    }

    private bool TrySwapHotbarSlots(int sourceHotbarSlot)
    {
        if (hotbarUI == null)
        {
            return false;
        }

        if (EventSystem.current == null)
        {
            return false;
        }

        PointerEventData pointerData = new PointerEventData(EventSystem.current)
        {
            position = Input.mousePosition
        };

        List<RaycastResult> results = new List<RaycastResult>();
        EventSystem.current.RaycastAll(pointerData, results);

        foreach (RaycastResult result in results)
        {
            if (result.gameObject == null)
            {
                continue;
            }

            Button button = result.gameObject.GetComponentInParent<Button>();
            if (button == null)
            {
                continue;
            }

            int targetHotbarSlot = hotbarUI.GetSlotIndex(button);
            if (targetHotbarSlot >= 0 && targetHotbarSlot != sourceHotbarSlot)
            {
                hotbarUI.SwapOrMoveSlot(sourceHotbarSlot, targetHotbarSlot);
                return true;
            }
        }

        return false;
    }

    private Transform FindDeepChild(Transform parent, string childName)
    {
        if (parent == null || string.IsNullOrEmpty(childName))
        {
            return null;
        }

        foreach (Transform child in parent)
        {
            if (child.name == childName)
            {
                return child;
            }

            Transform found = FindDeepChild(child, childName);
            if (found != null)
            {
                return found;
            }
        }

        return null;
    }

    private Transform FindItemsTransform()
    {
        Canvas[] canvases = FindObjectsByType<Canvas>(FindObjectsInactive.Include);
        foreach (Canvas canvas in canvases)
        {
            Transform inventoryUI = FindDeepChild(canvas.transform, "Inventory UI");
            if (inventoryUI != null)
            {
                Transform items = FindDeepChild(inventoryUI, "Items");
                if (items != null)
                {
                    return items;
                }
            }
        }

        Transform[] allTransforms = FindObjectsByType<Transform>(FindObjectsInactive.Include);
        foreach (Transform current in allTransforms)
        {
            if (current.name == "Items")
            {
                Transform parent = current.parent;
                if (parent != null && parent.name.Contains("Inventory"))
                {
                    return current;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Bangun grid inventory runtime (fallback untuk scene tanpa "Inventory UI/Items/Slot_N").
    /// Nama GO mengikuti konvensi yang dicari GetInventorySlotFromMouse: Slot_N di bawah
    /// "Items" dengan grandparent bernama mengandung "Inventory".
    /// </summary>
    private Transform CreateRuntimeGrid()
    {
        Canvas canvas = FindAnyObjectByType<Canvas>();
        if (canvas == null)
        {
            return null;
        }

        // Buang grid runtime lama dulu (self-heal bisa memanggil ini berkali-kali) supaya tidak menumpuk.
        this.DestroyRuntimeInventoryGrid();

        // PENTING: JANGAN reuse panel "Inventory UI" milik PlayerInventoryUI —
        // OnDisable-nya menjalankan CleanupRuntimeGeneratedUI yang menghancurkan
        // panel runtime-nya BESERTA grid kita (slotObject destroyed → drag mati).
        // Buat panel terpisah yang tidak punya lifecycle bergantung pada comp lain.
        GameObject panelObj = new GameObject("Inventory Drag Grid", typeof(RectTransform), typeof(Image));
        var panel = panelObj.transform;
        panel.SetParent(canvas.transform, false);
        runtimeInventoryGridRoot = panelObj;
        var panelRect = (RectTransform)panel;
        panelRect.anchorMin = new Vector2(0f, 1f);
        panelRect.anchorMax = new Vector2(0f, 1f);
        panelRect.pivot = new Vector2(0f, 1f);
        panelRect.anchoredPosition = new Vector2(24f, -90f);
        var panelImage = panelObj.GetComponent<Image>();
        panelImage.color = new Color(0.08f, 0.12f, 0.18f, 0.85f);

        GameObject itemsObj = new GameObject("Items", typeof(RectTransform));
        var items = itemsObj.transform;
        items.SetParent(panel, false);
        var itemsRect = (RectTransform)items;
        itemsRect.anchorMin = Vector2.zero;
        itemsRect.anchorMax = Vector2.one;
        itemsRect.offsetMin = new Vector2(12f, 12f);
        itemsRect.offsetMax = new Vector2(-12f, -12f);

        var layout = itemsObj.AddComponent<GridLayoutGroup>();
        layout.cellSize = new Vector2(56f, 56f);
        layout.spacing = new Vector2(6f, 6f);
        layout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        layout.constraintCount = 4;

        int total = inventory != null ? Mathf.Min(maxSlots, inventory.InventorySlotCount) : maxSlots;
        for (int i = 0; i < total; i++)
        {
            string slotName = $"Slot_{i}";
            if (FindDeepChild(items, slotName) != null)
            {
                continue;
            }

            GameObject slotObj = new GameObject(slotName, typeof(RectTransform), typeof(Image), typeof(EventTrigger));
            slotObj.transform.SetParent(items, false);
            var bg = slotObj.GetComponent<Image>();
            bg.color = new Color(0.16f, 0.2f, 0.28f, 0.9f);
            bg.raycastTarget = true;

            GameObject iconObj = new GameObject("ItemIcon", typeof(RectTransform), typeof(Image));
            iconObj.transform.SetParent(slotObj.transform, false);
            var iconRect = (RectTransform)iconObj.transform;
            iconRect.anchorMin = Vector2.zero;
            iconRect.anchorMax = Vector2.one;
            iconRect.offsetMin = new Vector2(6f, 6f);
            iconRect.offsetMax = new Vector2(-6f, -6f);
            var icon = iconObj.GetComponent<Image>();
            icon.raycastTarget = false;
            icon.enabled = false;

            GameObject countObj = new GameObject("CountTextInventory", typeof(RectTransform), typeof(TextMeshProUGUI));
            countObj.transform.SetParent(iconObj.transform, false);
            var countRect = (RectTransform)countObj.transform;
            countRect.anchorMin = new Vector2(1f, 0f);
            countRect.anchorMax = new Vector2(1f, 0f);
            countRect.pivot = new Vector2(1f, 0f);
            countRect.anchoredPosition = new Vector2(-2f, 2f);
            countRect.sizeDelta = new Vector2(40f, 22f);
            var countText = countObj.GetComponent<TextMeshProUGUI>();
            countText.text = string.Empty;
            countText.fontSize = 16f;
            countText.fontStyle = FontStyles.Bold;
            countText.color = Color.white;
            countText.alignment = TextAlignmentOptions.Right;
            countText.raycastTarget = false;
            countText.gameObject.SetActive(false);
        }

        Debug.Log($"[DraggableInventoryUI] Runtime inventory grid dibuat ({total} slot) sebagai drop target drag & drop.");
        return items;
    }
}
