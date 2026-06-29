using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public enum NotificationKind { Info, Success, Warning, Error }

/// <summary>
/// Small stacking text notifications, shown top-left of Live_scene under the
/// Back button. Call NotificationManager.Notify(...) from anywhere - it's
/// safe to call even when no NotificationManager exists in the current
/// scene (e.g. called from a persistent singleton while still in the main
/// menu); it just falls back to a console log in that case.
/// </summary>
public class NotificationManager : MonoBehaviour
{
    public static NotificationManager Instance { get; private set; }

    [SerializeField] private int   maxVisible      = 6;
    [SerializeField] private float lifetimeSeconds = 6f;
    [SerializeField] private float fadeSeconds     = 0.6f;
    [SerializeField] private int   fontSize        = 16;

    private readonly List<GameObject> _active = new List<GameObject>();

    private static readonly Color InfoColor    = new Color(0.85f, 0.85f, 0.90f);
    private static readonly Color SuccessColor = new Color(0.40f, 0.90f, 0.50f);
    private static readonly Color WarningColor = new Color(1.00f, 0.75f, 0.20f);
    private static readonly Color ErrorColor   = new Color(1.00f, 0.40f, 0.40f);

    private void Awake()
    {
        Instance = this;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // Public static entry point.
    public static void Notify(string message, NotificationKind kind = NotificationKind.Info)
    {
        if (Instance == null)
        {
            Debug.Log($"[Notify:{kind}] {message}");
            return;
        }
        Instance.Push(message, kind);
    }

    private void Push(string message, NotificationKind kind)
    {
        // Trim oldest if we're at capacity
        while (_active.Count >= maxVisible)
        {
            GameObject oldest = _active[0];
            _active.RemoveAt(0);
            if (oldest != null) Destroy(oldest);
        }

        GameObject item = BuildItem(message, kind);
        item.transform.SetParent(transform, false);
        item.transform.SetAsLastSibling();
        _active.Add(item);

        StartCoroutine(LifecycleRoutine(item));
    }

    private GameObject BuildItem(string message, NotificationKind kind)
    {
        var go = new GameObject("Notification");

        var rect = go.AddComponent<RectTransform>();
        rect.sizeDelta = new Vector2(0, fontSize + 8);

        var cg = go.AddComponent<CanvasGroup>();
        cg.alpha = 1f;

        var txt = go.AddComponent<TextMeshProUGUI>();
        txt.text = message;
        txt.fontSize = fontSize;
        txt.color = ColorFor(kind);
        txt.enableWordWrapping = true;
        txt.overflowMode = TextOverflowModes.Truncate;

        var le = go.AddComponent<LayoutElement>();
        le.minHeight = fontSize + 8;

        return go;
    }

    private static Color ColorFor(NotificationKind kind)
    {
        switch (kind)
        {
            case NotificationKind.Success: return SuccessColor;
            case NotificationKind.Warning: return WarningColor;
            case NotificationKind.Error:   return ErrorColor;
            default:                       return InfoColor;
        }
    }

    private IEnumerator LifecycleRoutine(GameObject item)
    {
        yield return new WaitForSeconds(lifetimeSeconds);
        if (item == null) yield break;

        var cg = item.GetComponent<CanvasGroup>();
        float t = 0f;
        while (t < fadeSeconds)
        {
            if (item == null) yield break;
            t += Time.deltaTime;
            if (cg != null) cg.alpha = 1f - (t / fadeSeconds);
            yield return null;
        }

        _active.Remove(item);
        if (item != null) Destroy(item);
    }
}
