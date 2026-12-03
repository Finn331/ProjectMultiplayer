using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Multitouch-safe, resolution-normalized touch look surface for mobile FPS camera control.
/// Accumulates drag deltas across sub-frame touch events so fast swipes never drop samples,
/// and isolates a single active pointer ID so pressing Jump/Fire/Joystick never hijacks aim.
/// </summary>
public class LookArea : MonoBehaviour, IDragHandler, IPointerDownHandler, IPointerUpHandler, ICancelHandler
{
    private const float ReferenceScreenHeight = 1080f;

    public Vector2 LookDelta { get; private set; }
    public bool IsDragging => activePointerId != int.MinValue;

    private int activePointerId = int.MinValue;

    public void OnPointerDown(PointerEventData eventData)
    {
        if (eventData == null) return;
        if (activePointerId == int.MinValue)
        {
            activePointerId = eventData.pointerId;
        }
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (eventData == null) return;

        // If another finger is already driving camera look, ignore stray drags.
        if (activePointerId == int.MinValue)
        {
            activePointerId = eventData.pointerId;
        }
        else if (eventData.pointerId != activePointerId)
        {
            return;
        }

        // Normalize pixel delta to a 1080p reference height so sensitivity feels identical
        // across phone resolutions and Unity Device Simulator window scales.
        float heightScale = ReferenceScreenHeight / Mathf.Max(360f, Screen.height);
        LookDelta += eventData.delta * heightScale;
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        if (eventData != null && eventData.pointerId == activePointerId)
        {
            activePointerId = int.MinValue;
        }
    }

    public void OnCancel(BaseEventData eventData)
    {
        activePointerId = int.MinValue;
    }

    private void OnDisable()
    {
        activePointerId = int.MinValue;
        LookDelta = Vector2.zero;
    }

    public void ResetDelta()
    {
        LookDelta = Vector2.zero;
    }
}
