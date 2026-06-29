using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Editor test harness for UILineChart / UIColumnChart, using the same
/// sample numbers as the dashboard mockup (efficiency vs a 90% target,
/// WIP per station vs a 16-unit threshold). Attach next to your chart(s),
/// assign the references, and use the right-click context menu in Play
/// mode to verify layout, colors, and the zero/threshold behavior before
/// wiring up real MQTT data.
/// </summary>
public class ChartDemoFeeder : MonoBehaviour
{
    [SerializeField] private UILineChart lineChart;
    [SerializeField] private UIColumnChart columnChart;

    [ContextMenu("Reset To Zero")]
    public void ResetToZero()
    {
        if (lineChart != null) lineChart.Init();
        if (columnChart != null) columnChart.Init();
    }

    [ContextMenu("Load Mock Efficiency + WIP")]
    public void LoadMock()
    {
        if (lineChart != null)
        {
            var efficiency = new List<float> { 80f, 82f, 79f, 81f, 76f, 78f, 83f, 85f, 82f };
            var hours = new List<string> { "08:00", "09:00", "10:00", "11:00", "12:00", "13:00", "14:00", "15:00", "16:00" };
            lineChart.SetTarget(90f);
            lineChart.SetData(efficiency, hours);
        }

        if (columnChart != null)
        {
            var wip = new List<float> { 14f, 28f, 16f, 12f, 22f, 15f, 10f, 18f };
            var stations = new List<string> { "ST-01", "ST-02", "ST-03", "ST-04", "ST-05", "ST-06", "ST-07", "ST-08" };
            columnChart.SetThreshold(16f);
            columnChart.SetData(wip, stations);
        }
    }
}
