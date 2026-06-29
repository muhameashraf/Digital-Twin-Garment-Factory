using UnityEngine;
using TMPro;

/// <summary>
/// Drives a live, real-time clock and date display. Updates once per second
/// (not every frame) to avoid unnecessary string allocation/GC churn.
/// Attach anywhere and assign the Time/Date text fields in the Inspector -
/// works whether they're on the same object or two separate ones.
/// </summary>
public class LiveClockDisplay : MonoBehaviour
{
    [Header("Targets")]
    [Tooltip("Text element showing the current time (e.g. TXT_Time).")]
    [SerializeField] private TMP_Text timeText;
    [Tooltip("Text element showing the current date (e.g. TXT_date). Optional.")]
    [SerializeField] private TMP_Text dateText;

    [Header("Format")]
    [Tooltip(".NET time format string. Default: 12-hour clock with AM/PM, e.g. '02:45:09 PM'.")]
    [SerializeField] private string timeFormat = "hh:mm:ss tt";
    [Tooltip(".NET date format string. Default: e.g. 'Tuesday, June 16, 2026'.")]
    [SerializeField] private string dateFormat = "dddd, MMMM d, yyyy";
    [Tooltip("Use the local system clock (true) or UTC (false).")]
    [SerializeField] private bool useLocalTime = true;

    float timer;

    void OnEnable()
    {
        timer = 0f;
        Refresh(); // show correct time immediately, don't wait a full second
    }

    void Update()
    {
        timer += Time.unscaledDeltaTime;
        if (timer < 1f) return;
        timer = 0f;
        Refresh();
    }

    void Refresh()
    {
        var now = useLocalTime ? System.DateTime.Now : System.DateTime.UtcNow;
        if (timeText != null) timeText.text = now.ToString(timeFormat);
        if (dateText != null) dateText.text = now.ToString(dateFormat);
    }
}
