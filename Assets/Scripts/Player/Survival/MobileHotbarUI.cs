using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class MobileHotbarUI : MonoBehaviour
{
    [Header("Reference")]
    public PlayerInventory inventory;
    public NetworkInventoryBridge networkBridge;

    [Header("UI")]
    public System.Collections.Generic.List<Button> slotButtons = new System.Collections.Generic.List<Button>();
    public System.Collections.Generic.List<Image> slotIcons = new System.Collections.Generic.List<Image>();

    [Header("Setting")]
    public int maxSlots = 5;

    [Header("Visual")]
    public Color normalColor = Color.white;
    public Color selectedColor = Color.yellow;

    [Header("Mobile Input")]
    public float swipeThreshold = 50f;

    [Header("Icon")]
    public ItemIconDatabase iconDatabase;

    [Header("Item Count UI")]
    public System.Collections.Generic.List<TMP_Text> slotCounts = new System.Collections.Generic.List<TMP_Text>();

    [Header("Drag Settings")]
    [SerializeField] private bool enableHotbarDrag = true;
    [HideInInspector] public Action<int, ItemType> OnSlotDragStart;
    [HideInInspector] public Action<ItemType, int> OnSlotDragEnd;
    [HideInInspector] public Func<int, ItemType, bool> OnSlotLongPressForSplit;
    [HideInInspector] public Action<int> OnSlotPointerUpForSplit;

    public event Action<int, ItemType?> SelectedSlotChanged;

    private static MobileHotbarUI activeLocalInstance;

    private int selectedSlot = -1;
    private bool manuallyDeselectedToFists;
    private int lastSlotTapFrame = -1;
    private int lastSlotTapIndex = -1;
    private int dragSourceSlot = -1;
    private ItemType? draggedItemType;
    private bool dragEventsInitialized;
    private int lastSelectedSlotBroadcast = int.MinValue;
    private ItemType? lastSelectedItemBroadcast;

    /// <summary>
    /// Root UI hotbar yang DIBUAT saat runtime. Disimpan supaya bisa dihancurkan bersama komponen ini;
    /// tanpa ini, slot runtime (yang di-parent ke Canvas scene, bukan ke GameObject ini) akan tertinggal
    /// sebagai UI yatim saat owner-nya dihancurkan — mis. player sementara di scene menu.
    /// </summary>
    private GameObject runtimeHotbarBar;

    private int SlotCount => inventory != null ? Mathf.Min(Mathf.Max(1, maxSlots), inventory.HotbarSlotCount) : Mathf.Max(1, maxSlots);
    public int SelectedSlotIndex => selectedSlot;
    public ItemType? SelectedItem => this.GetSlotItem(selectedSlot);
    public bool IsDeselectedToFists => manuallyDeselectedToFists || selectedSlot < 0 || SelectedItem == null;

    private void Awake()
    {
        this.ResolveReferences();
    }

    public static MobileHotbarUI ActiveLocalInstance => activeLocalInstance;

    private void OnEnable()
    {
        this.ResolveReferences();

        if (Application.isPlaying && !this.HasLocalInventoryAuthority())
        {
            enabled = false;
            return;
        }

        activeLocalInstance = this;

        this.FindHotbarSlots();
        if (slotButtons.Count == 0)
        {
            // Scene ini tidak punya HotbarSlotUI (hanya Gameplay). Tanpa slot GO,
            // drag BeginDrag/EndDrag tidak pernah terpasang dan hotbar tidak terlihat.
            this.CreateRuntimeHotbarSlots();
        }
        this.SubscribeInventory();
        this.SetupDragEvents();
        this.Refresh();
    }

    /// <summary>Buat slot hotbar runtime (maxSlots tombol) di bawah canvas utama.</summary>
    private void CreateRuntimeHotbarSlots()
    {
        Canvas canvas = FindAnyObjectByType<Canvas>();
        if (canvas == null)
        {
            return;
        }

        // Slot runtime lama (kalau ada) dibuang dulu supaya tidak menumpuk.
        this.DestroyRuntimeHotbarSlots();
        slotButtons.Clear();
        slotIcons.Clear();
        slotCounts.Clear();

        GameObject bar = new GameObject("Hotbar Bar", typeof(RectTransform), typeof(Image));
        bar.transform.SetParent(canvas.transform, false);
        runtimeHotbarBar = bar;
        var barRect = (RectTransform)bar.transform;
        barRect.anchorMin = new Vector2(0.5f, 0f);
        barRect.anchorMax = new Vector2(0.5f, 0f);
        barRect.pivot = new Vector2(0.5f, 0f);
        barRect.anchoredPosition = new Vector2(0f, 16f);
        var barImage = bar.GetComponent<Image>();
        barImage.color = new Color(0f, 0f, 0f, 0.35f);
        barImage.raycastTarget = false;

        var layout = bar.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 8f;
        layout.padding = new RectOffset(8, 8, 8, 8);
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;

        int count = Mathf.Max(1, maxSlots);
        for (int i = 0; i < count; i++)
        {
            GameObject slotObj = new GameObject($"HotbarSlotUI_{i}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(EventTrigger));
            slotObj.transform.SetParent(bar.transform, false);
            var slotLayout = slotObj.AddComponent<LayoutElement>();
            slotLayout.minWidth = 58f;
            slotLayout.minHeight = 58f;
            var slotImage = slotObj.GetComponent<Image>();
            slotImage.color = new Color(0.14f, 0.18f, 0.26f, 0.95f);

            GameObject iconObj = new GameObject("Icon", typeof(RectTransform), typeof(Image));
            iconObj.transform.SetParent(slotObj.transform, false);
            var iconRect = (RectTransform)iconObj.transform;
            iconRect.anchorMin = Vector2.zero;
            iconRect.anchorMax = Vector2.one;
            iconRect.offsetMin = new Vector2(6f, 6f);
            iconRect.offsetMax = new Vector2(-6f, -6f);
            var icon = iconObj.GetComponent<Image>();
            icon.raycastTarget = false;
            icon.enabled = false;
            slotIcons.Add(icon);

            GameObject countObj = new GameObject("CountText", typeof(RectTransform), typeof(TextMeshProUGUI));
            countObj.transform.SetParent(slotObj.transform, false);
            var countRect = (RectTransform)countObj.transform;
            countRect.anchorMin = new Vector2(1f, 0f);
            countRect.anchorMax = new Vector2(1f, 0f);
            countRect.pivot = new Vector2(1f, 0f);
            countRect.anchoredPosition = new Vector2(-2f, 2f);
            countRect.sizeDelta = new Vector2(36f, 20f);
            var countText = countObj.GetComponent<TextMeshProUGUI>();
            countText.fontSize = 15f;
            countText.fontStyle = FontStyles.Bold;
            countText.color = Color.white;
            countText.alignment = TextAlignmentOptions.Right;
            countText.raycastTarget = false;
            countText.gameObject.SetActive(false);
            slotCounts.Add(countText);

            var slotBtn = slotObj.GetComponent<Button>();
            int capturedSlotIndex = i;
            slotBtn.onClick.AddListener(() => this.OnSlotTapped(capturedSlotIndex));
            slotButtons.Add(slotBtn);
        }

        Debug.Log($"[MobileHotbarUI] Runtime hotbar dibuat ({count} slot) — scene tidak punya HotbarSlotUI.");
    }

    private void FindHotbarSlots()
    {
        if (slotButtons.Count > 0 && slotButtons[0] != null) return;

        slotButtons.Clear();
        slotIcons.Clear();
        slotCounts.Clear();

        HotbarSlotUI[] slots = FindObjectsByType<HotbarSlotUI>(FindObjectsInactive.Include);
        System.Array.Sort(slots, (a, b) => a.slotIndex.CompareTo(b.slotIndex));

        int count = 0;
        foreach (var slot in slots)
        {
            if (count >= Mathf.Max(1, maxSlots)) break;

            Button btn = slot.GetComponent<Button>();
            if (btn != null) slotButtons.Add(btn);
            else { slotIcons.Add(null); slotCounts.Add(null); count++; continue; }

            Transform iconTransform = slot.transform.Find("Icon");
            if (iconTransform != null)
            {
                Image img = iconTransform.GetComponent<Image>();
                slotIcons.Add(img);
            }
            else
            {
                slotIcons.Add(null);
            }

            Transform countTransform = slot.transform.Find("CountText");
            if (countTransform != null)
            {
                TMP_Text txt = countTransform.GetComponent<TMP_Text>();
                slotCounts.Add(txt);
            }
            else
            {
                slotCounts.Add(null);
            }

            count++;
        }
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

    private void OnDisable()
    {
        if (activeLocalInstance == this)
        {
            activeLocalInstance = null;
        }

        this.UnsubscribeInventory();
        this.DestroyRuntimeHotbarSlots();
    }

    private void OnDestroy()
    {
        this.DestroyRuntimeHotbarSlots();
    }

    /// <summary>
    /// Hancurkan UI hotbar hasil pembuatan runtime (lihat runtimeHotbarBar). Aman dipanggil berkali-kali;
    /// slot yang di-author di scene (Gameplay) tidak tersentuh karena tidak pernah dicatat di sini.
    /// </summary>
    private void DestroyRuntimeHotbarSlots()
    {
        if (runtimeHotbarBar != null)
        {
            if (Application.isPlaying)
            {
                Destroy(runtimeHotbarBar);
            }
            else
            {
                DestroyImmediate(runtimeHotbarBar);
            }

            runtimeHotbarBar = null;
        }

        slotButtons.Clear();
        slotIcons.Clear();
        slotCounts.Clear();
    }

    private void OnValidate()
    {
        if (maxSlots < 1)
        {
            maxSlots = 1;
        }
    }

    private void Update()
    {
        this.HandleSwipe();
        this.HandleKeyboardSlotShortcuts();
    }

    private void HandleKeyboardSlotShortcuts()
    {
        if (!this.HasLocalInventoryAuthority())
        {
            return;
        }

        if (Input.GetKeyDown(KeyCode.Alpha0) || Input.GetKeyDown(KeyCode.BackQuote))
        {
            this.DeselectToFists();
            return;
        }

        int count = Mathf.Min(SlotCount, 9);
        for (int i = 0; i < count; i++)
        {
            if (Input.GetKeyDown(KeyCode.Alpha1 + i))
            {
                this.OnSlotTapped(i);
                return;
            }
        }
    }

    private void ResolveReferences()
    {
        if (inventory == null)
        {
            inventory = GetComponent<PlayerInventory>();
        }

        if (networkBridge == null)
        {
            networkBridge = GetComponent<NetworkInventoryBridge>();
        }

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
    }

    private void SubscribeInventory()
    {
        if (inventory == null)
        {
            return;
        }

        inventory.InventoryChanged -= this.OnInventoryChanged;
        inventory.InventoryChanged += this.OnInventoryChanged;
    }

    private void UnsubscribeInventory()
    {
        if (inventory == null)
        {
            return;
        }

        inventory.InventoryChanged -= this.OnInventoryChanged;
    }

    private void OnInventoryChanged()
    {
        this.Refresh();
    }

    public int GetHotbarGlobalSlotIndex(int hotbarSlotIndex)
    {
        if (inventory == null || hotbarSlotIndex < 0 || hotbarSlotIndex >= SlotCount)
        {
            return -1;
        }

        return inventory.HotbarStartIndex + hotbarSlotIndex;
    }

    public ItemType? GetSlotItem(int hotbarSlotIndex)
    {
        int globalSlotIndex = this.GetHotbarGlobalSlotIndex(hotbarSlotIndex);
        return globalSlotIndex >= 0 && inventory != null ? inventory.GetSlotItemType(globalSlotIndex) : (ItemType?)null;
    }

    public int GetSlotAmount(int hotbarSlotIndex)
    {
        int globalSlotIndex = this.GetHotbarGlobalSlotIndex(hotbarSlotIndex);
        return globalSlotIndex >= 0 && inventory != null ? inventory.GetSlotAmount(globalSlotIndex) : 0;
    }

    public bool NotifySlotLongPressForSplit(int hotbarSlotIndex)
    {
        ItemType? slotItem = this.GetSlotItem(hotbarSlotIndex);
        if (slotItem == null || this.GetSlotAmount(hotbarSlotIndex) <= 1)
        {
            return false;
        }

        return OnSlotLongPressForSplit != null && OnSlotLongPressForSplit.Invoke(hotbarSlotIndex, slotItem.Value);
    }

    public void NotifySlotPointerUpForSplit(int hotbarSlotIndex)
    {
        OnSlotPointerUpForSplit?.Invoke(hotbarSlotIndex);
    }

    public void Refresh()
    {
        this.ResolveReferences();
        this.EnsureSelectedSlotValidity();

        for (int i = 0; i < slotButtons.Count; i++)
        {
            Button button = slotButtons[i];
            if (button != null && button.image != null)
            {
                button.image.color = i == selectedSlot ? selectedColor : normalColor;
            }

            Image icon = i < slotIcons.Count ? slotIcons[i] : null;
            TMP_Text countLabel = i < slotCounts.Count ? slotCounts[i] : null;

            if (i >= SlotCount || inventory == null)
            {
                this.ClearSlotVisual(icon, countLabel);
                continue;
            }

            ItemType? itemType = this.GetSlotItem(i);
            int amount = this.GetSlotAmount(i);
            if (itemType == null || amount <= 0)
            {
                this.ClearSlotVisual(icon, countLabel);
                continue;
            }

            if (icon != null)
            {
                Sprite sprite = iconDatabase != null ? iconDatabase.GetIcon(itemType.Value) : null;
                if (sprite != null)
                {
                    icon.sprite = sprite;
                    icon.gameObject.SetActive(true);
                    icon.enabled = true;
                }
                else if (iconDatabase == null)
                {
                    icon.gameObject.SetActive(true);
                    icon.enabled = false;
                }
                else
                {
                    icon.sprite = null;
                    icon.gameObject.SetActive(false);
                }
            }

            if (countLabel != null)
            {
                countLabel.text = amount.ToString();
                countLabel.gameObject.SetActive(true);
            }
        }

        this.BroadcastSelectedStateIfNeeded();
    }

    private void ClearSlotVisual(Image icon, TMP_Text countLabel)
    {
        if (icon != null)
        {
            icon.sprite = null;
            icon.enabled = false;
        }

        if (countLabel != null)
        {
            countLabel.text = string.Empty;
            countLabel.gameObject.SetActive(false);
        }
    }

    private void BroadcastSelectedStateIfNeeded()
    {
        ItemType? currentItem = this.SelectedItem;
        if (lastSelectedSlotBroadcast == selectedSlot && lastSelectedItemBroadcast == currentItem)
        {
            return;
        }

        lastSelectedSlotBroadcast = selectedSlot;
        lastSelectedItemBroadcast = currentItem;
        SelectedSlotChanged?.Invoke(selectedSlot, currentItem);
    }

    public void SelectSlot(int slotIndex)
    {
        if (slotIndex < 0 || slotIndex >= SlotCount)
        {
            return;
        }

        manuallyDeselectedToFists = false;
        selectedSlot = slotIndex;
        this.Refresh();
    }

    /// <summary>
    /// Handler ketukan slot hotbar dari user (UI tap atau tombol 1..5).
    /// Jika slot yang sudah dipilih &amp; berisi item ditekan lagi (tekan 2 kali), hotbar di-deselect
    /// sehingga player langsung beralih ke Fists meski seluruh slot hotbar penuh.
    /// </summary>
    public void OnSlotTapped(int slotIndex)
    {
        if (slotIndex < 0 || slotIndex >= SlotCount)
        {
            return;
        }

        if (Application.isPlaying && lastSlotTapFrame == Time.frameCount && lastSlotTapIndex == slotIndex)
        {
            return;
        }
        lastSlotTapFrame = Time.frameCount;
        lastSlotTapIndex = slotIndex;

        if (selectedSlot == slotIndex && this.GetSlotItem(slotIndex) != null)
        {
            this.DeselectToFists();
            return;
        }

        manuallyDeselectedToFists = false;
        selectedSlot = slotIndex;
        this.Refresh();
    }

    /// <summary>Lepas pilihan hotbar aktif agar player beralih ke Fists.</summary>
    public void DeselectToFists()
    {
        manuallyDeselectedToFists = true;
        selectedSlot = -1;
        this.Refresh();
    }

    public void SelectNext()
    {
        if (SlotCount <= 0)
        {
            return;
        }

        int next = selectedSlot < 0 ? -1 : selectedSlot;
        for (int attempt = 0; attempt < SlotCount; attempt++)
        {
            next = (next + 1 + SlotCount) % SlotCount;
            if (this.GetSlotItem(next) != null)
            {
                this.SelectSlot(next);
                return;
            }
        }

        selectedSlot = -1;
        this.Refresh();
    }

    public void SelectPrevious()
    {
        if (SlotCount <= 0)
        {
            return;
        }

        int previous = selectedSlot < 0 ? 0 : selectedSlot;
        for (int attempt = 0; attempt < SlotCount; attempt++)
        {
            previous = (previous - 1 + SlotCount) % SlotCount;
            if (this.GetSlotItem(previous) != null)
            {
                this.SelectSlot(previous);
                return;
            }
        }

        selectedSlot = -1;
        this.Refresh();
    }

    private void HandleSwipe()
    {
        if (Input.touchCount == 0)
        {
            return;
        }

        Touch touch = Input.GetTouch(0);
        if (touch.phase != TouchPhase.Ended)
        {
            return;
        }

        if (touch.deltaPosition.x > swipeThreshold)
        {
            this.SelectNext();
        }
        else if (touch.deltaPosition.x < -swipeThreshold)
        {
            this.SelectPrevious();
        }
    }

    public void DropSelectedItem()
    {
        if (selectedSlot < 0)
        {
            return;
        }

        this.DropFromSlot(selectedSlot);
    }

    public void DropFromSlot(int hotbarSlotIndex)
    {
        int globalSlotIndex = this.GetHotbarGlobalSlotIndex(hotbarSlotIndex);
        if (globalSlotIndex < 0 || inventory == null || inventory.IsSlotEmpty(globalSlotIndex))
        {
            return;
        }

        bool dropRequested;
        FusionPlayerInventory fusionInventory = GetComponent<FusionPlayerInventory>();
        if (fusionInventory != null)
        {
            dropRequested = fusionInventory.RequestDropFromSlot(globalSlotIndex, 1);
        }
        else if (networkBridge != null && networkBridge.UseNetworkedInventory)
        {
            dropRequested = networkBridge.TryRequestDropFromSlot(globalSlotIndex, 1);
        }
        else
        {
            dropRequested = inventory.DropItemFromSlot(globalSlotIndex, 1);
        }

        if (!dropRequested)
        {
            return;
        }

        if (inventory.IsSlotEmpty(globalSlotIndex) && selectedSlot == hotbarSlotIndex)
        {
            selectedSlot = this.FindFirstOccupiedSlot();
        }

        this.Refresh();
    }

    public bool AssignInventorySlotToHotbar(int sourceInventorySlot, int hotbarSlotIndex)
    {
        int targetGlobalSlotIndex = this.GetHotbarGlobalSlotIndex(hotbarSlotIndex);
        if (inventory == null || targetGlobalSlotIndex < 0)
        {
            return false;
        }

        bool moved = networkBridge != null && networkBridge.UseNetworkedInventory
            ? networkBridge.TryRequestMoveSlot(sourceInventorySlot, targetGlobalSlotIndex)
            : inventory.MoveOrSwapSlot(sourceInventorySlot, targetGlobalSlotIndex);

        if (moved)
        {
            selectedSlot = hotbarSlotIndex;
            this.Refresh();
        }

        return moved;
    }

    public void SwapOrMoveSlot(int sourceHotbarSlot, int targetHotbarSlot)
    {
        int sourceGlobal = this.GetHotbarGlobalSlotIndex(sourceHotbarSlot);
        int targetGlobal = this.GetHotbarGlobalSlotIndex(targetHotbarSlot);
        if (sourceGlobal < 0 || targetGlobal < 0)
        {
            return;
        }

        bool moved = networkBridge != null && networkBridge.UseNetworkedInventory
            ? networkBridge.TryRequestMoveSlot(sourceGlobal, targetGlobal)
            : inventory != null && inventory.MoveOrSwapSlot(sourceGlobal, targetGlobal);

        if (!moved)
        {
            return;
        }

        if (selectedSlot == sourceHotbarSlot)
        {
            selectedSlot = targetHotbarSlot;
        }
        else if (selectedSlot == targetHotbarSlot)
        {
            selectedSlot = sourceHotbarSlot;
        }

        this.Refresh();
    }

    public void SwapSlot(int sourceHotbarSlot, int targetHotbarSlot)
    {
        this.SwapOrMoveSlot(sourceHotbarSlot, targetHotbarSlot);
    }

    public bool MoveHotbarSlotToInventory(int hotbarSlotIndex, int inventorySlotIndex)
    {
        int sourceGlobal = this.GetHotbarGlobalSlotIndex(hotbarSlotIndex);
        if (sourceGlobal < 0 || inventory == null || inventorySlotIndex < 0 || inventorySlotIndex >= inventory.InventorySlotCount)
        {
            return false;
        }

        bool moved = networkBridge != null && networkBridge.UseNetworkedInventory
            ? networkBridge.TryRequestMoveSlot(sourceGlobal, inventorySlotIndex)
            : inventory.MoveOrSwapSlot(sourceGlobal, inventorySlotIndex);

        if (moved && selectedSlot == hotbarSlotIndex && inventory.IsSlotEmpty(sourceGlobal))
        {
            selectedSlot = this.FindFirstOccupiedSlot();
        }

        if (moved)
        {
            this.Refresh();
        }

        return moved;
    }

    public void AssignToSlot(int hotbarSlotIndex, ItemType type)
    {
        if (inventory == null)
        {
            return;
        }

        int sourceSlotIndex = inventory.FindFirstSlotWithItemType(type);
        if (sourceSlotIndex < 0)
        {
            return;
        }

        this.AssignInventorySlotToHotbar(sourceSlotIndex, hotbarSlotIndex);
    }

    public int GetSlotIndex(Button button)
    {
        if (button == null)
        {
            return -1;
        }

        for (int i = 0; i < slotButtons.Count; i++)
        {
            if (slotButtons[i] == button)
            {
                return i;
            }
        }

        return -1;
    }

    public int GetFirstEmptySlot()
    {
        for (int i = 0; i < SlotCount; i++)
        {
            if (this.GetSlotItem(i) == null)
            {
                return i;
            }
        }

        return -1;
    }

    private void SetupDragEvents()
    {
        if (dragEventsInitialized || !enableHotbarDrag)
        {
            return;
        }

        for (int i = 0; i < slotButtons.Count; i++)
        {
            Button slotButton = slotButtons[i];
            if (slotButton == null)
            {
                continue;
            }

            int slotIndex = i;
            EventTrigger trigger = slotButton.GetComponent<EventTrigger>();
            if (trigger == null)
            {
                trigger = slotButton.gameObject.AddComponent<EventTrigger>();
            }

            EventTrigger.Entry beginDrag = new EventTrigger.Entry { eventID = EventTriggerType.BeginDrag };
            beginDrag.callback.AddListener(_ => this.OnHotbarSlotDragStart(slotIndex));
            trigger.triggers.Add(beginDrag);

            EventTrigger.Entry endDrag = new EventTrigger.Entry { eventID = EventTriggerType.EndDrag };
            endDrag.callback.AddListener(_ => this.OnHotbarSlotDragEnd(slotIndex));
            trigger.triggers.Add(endDrag);
        }

        dragEventsInitialized = true;
    }

    private void OnHotbarSlotDragStart(int slotIndex)
    {
        ItemType? slotItem = this.GetSlotItem(slotIndex);
        if (slotItem == null)
        {
            return;
        }

        draggedItemType = slotItem;
        dragSourceSlot = slotIndex;
        OnSlotDragStart?.Invoke(slotIndex, slotItem.Value);
    }

    private void OnHotbarSlotDragEnd(int slotIndex)
    {
        if (draggedItemType == null)
        {
            return;
        }

        ItemType itemType = draggedItemType.Value;
        OnSlotDragEnd?.Invoke(itemType, dragSourceSlot);
        draggedItemType = null;
        dragSourceSlot = -1;
    }

    private void EnsureSelectedSlotValidity()
    {
        if (selectedSlot >= SlotCount)
        {
            selectedSlot = -1;
        }

        if (manuallyDeselectedToFists)
        {
            selectedSlot = -1;
            return;
        }

        if (selectedSlot >= 0)
        {
            return;
        }

        selectedSlot = this.FindFirstOccupiedSlot();
    }

    private int FindFirstOccupiedSlot()
    {
        for (int i = 0; i < SlotCount; i++)
        {
            if (this.GetSlotItem(i) != null)
            {
                return i;
            }
        }

        return -1;
    }
}
