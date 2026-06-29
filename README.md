# 🏭 Bottleneck Garment Twin

> **Real-Time Predictive Digital Twin for Garment Factory Sewing Lines**  
> NTI Digital Twin On-the-Job Training Program — Graduation Project  
> Cairo University · Electronics & Communication Engineering

---

## 📌 Project Overview

The **Bottleneck Garment Twin** is a real-time, AI-powered Digital Twin built in Unity that monitors a garment factory sewing line, detects production bottlenecks before they cascade, and identifies the **root cause machine** — not just the symptom.

The system connects live to the factory floor via MQTT (ESP32 edge sensors), runs an ensemble of three ONNX AI models inside Unity, and visualizes all predictions on a real-time dashboard — giving supervisors a 20–60 minute early warning advantage over manual observation.

---

## 🗂️ Project Architecture

```
BottleneckGarmentTwin/
├── Assets/
│   ├── Scenes/
│   │   ├── ManagerScene.unity          # Persistent manager (DontDestroyOnLoad)
│   │   ├── DashboardScene.unity        # KPI dashboard & charts
│   │   └── StationsScene.unity         # Per-machine 3D visualization
│   │
│   ├── Scripts/
│   │   ├── Core/
│   │   │   ├── MQTTManager.cs          # Live broker connection + auto-reconnect
│   │   │   ├── SceneController.cs      # Multi-scene load/unload orchestration
│   │   │   └── DataBus.cs              # Shared data pipeline (ScriptableObject)
│   │   │
│   │   ├── AI/
│   │   │   ├── LSTMInference.cs        # LSTM bottleneck probability predictor
│   │   │   ├── IsolationForestInference.cs  # Anomaly detection
│   │   │   ├── GNNInference.cs         # Root cause vs downstream classification
│   │   │   └── EnsembleOrchestrator.cs # Combines all three model outputs
│   │   │
│   │   ├── Dashboard/
│   │   │   ├── DashboardAdapter.cs     # Bridges AI predictions → UI hierarchy
│   │   │   ├── UILineChart.cs          # Reusable line chart prefab controller
│   │   │   ├── UIColumnChart.cs        # Reusable column chart prefab controller
│   │   │   ├── ChartDrawUtils.cs       # Drawing helpers
│   │   │   ├── ChartGridRenderer.cs    # Grid & axis rendering
│   │   │   └── LiveClockDisplay.cs     # Real-time clock overlay
│   │   │
│   │   └── Settings/
│   │       └── UISettings.cs           # ScriptableObject — Inspector-exposed UI params
│   │
│   ├── Models/                         # ONNX model files
│   │   ├── lstm_bottleneck.onnx
│   │   ├── isolation_forest.onnx
│   │   └── gnn_root_cause.onnx
│   │
│   └── Prefabs/
│       ├── UILineChart.prefab
│       └── UIColumnChart.prefab
│
├── PythonSimulation/                   # Offline data generation & model training
│   ├── simulate_line.py                # Generates per-machine CSVs (26 columns)
│   ├── inject_scenarios.py             # Injects 4 bottleneck scenarios with WIP cascade
│   ├── train_lstm.py
│   ├── train_isolation_forest.py
│   ├── train_gnn.py
│   └── export_onnx.py                  # Exports all models to ONNX format
│
└── README.md
```

---

## 🧠 AI Model Ensemble

Three models run simultaneously inside Unity using the **Unity AI Inference Engine (formerly Sentis)**. Each model answers a different question:

| Model | Task | Input Features | Output |
|---|---|---|---|
| **LSTM** | Next-cycle bottleneck probability per station | Cycle time, WIP, efficiency (time-series window) | Probability 0–1 per station |
| **Isolation Forest** | Anomaly detection in machine behavior | SMV deviation, throughput rate, idle ratio | Anomaly score (-1 / +1) |
| **GNN** | Root cause vs downstream victim classification | Inter-station WIP flow graph | Root cause flag per node |

### Why All Three?

- The **LSTM** catches *when* a problem is starting (trend over time).
- The **Isolation Forest** confirms *whether* the behavior is statistically abnormal.
- The **GNN** tells you *which* machine to actually fix — isolating the root cause from downstream machines that look slow but are just waiting.

The `EnsembleOrchestrator.cs` combines outputs and produces a final alert with confidence score and recommended action.

---

## 🏗️ Multi-Scene Architecture

The project uses a **three-scene architecture** to separate concerns and keep the runtime lightweight:

```
ManagerScene  (always loaded — DontDestroyOnLoad)
│
├── MQTTManager         ← live data ingestion
├── EnsembleOrchestrator ← AI inference loop
└── DataBus             ← shared state (ScriptableObject)
         │
         ├── DashboardScene   (additive load)
         │   └── Charts, KPIs, clock, alerts
         │
         └── StationsScene    (additive load)
             └── 3D sewing line, per-machine state visualization
```

**ManagerScene** never unloads. Switching between Dashboard and Stations views is additive — no data is lost during transitions.

---

## 📡 MQTT Data Pipeline

Edge layer uses **ESP32** devices on each sewing machine, publishing to an MQTT broker on the local factory network.

### Topic Structure

```
factory/line/{line_id}/station/{station_id}/telemetry
```

### Payload Schema (JSON)

```json
{
  "station_id": "S04",
  "timestamp": 1719600000,
  "cycle_time_ms": 4320,
  "wip_units": 17,
  "efficiency_pct": 71.4,
  "smv": 3.8,
  "idle_ratio": 0.12,
  "throughput_per_hr": 83
}
```

### Connection Features

- Auto-reconnect with exponential backoff
- QoS 1 for telemetry topics
- Graceful handling of broker unavailability (falls back to simulation data)

---

## ⚙️ Setup & Installation

### Prerequisites

| Requirement | Version |
|---|---|
| Unity | 2022.3 LTS or later |
| Unity AI Inference Engine (Sentis) | 1.4+ |
| M2MQTT Unity package | Latest |
| .NET | 4.x (set in Player Settings) |
| MQTT Broker | Mosquitto 2.x (local) or any cloud broker |
| Python (for simulation/training only) | 3.10+ |

### Step 1 — Clone the Repository

```bash
git clone https://github.com/AbdelrhmanEladawy/bottleneck-garment-twin.git
cd bottleneck-garment-twin
```

### Step 2 — Open in Unity

1. Open **Unity Hub**
2. Click **Add project from disk**
3. Select the cloned folder
4. Open with **Unity 2022.3 LTS** or later

### Step 3 — Install Required Packages

In Unity: **Window → Package Manager**

| Package | Source |
|---|---|
| AI Inference Engine (Sentis) | Unity Registry |
| M2MQTT | Add by git URL: `https://github.com/CE-SDV-Unity/M2MqttUnity.git` |

### Step 4 — Configure MQTT Connection

Open `Assets/Settings/UISettings` ScriptableObject in the Inspector:

```
Broker Host   →  192.168.1.100   (your broker IP)
Broker Port   →  1883
Client ID     →  unity-twin-01
Topic Root    →  factory/line/01
```

### Step 5 — Load the Entry Scene

1. Open `Assets/Scenes/ManagerScene.unity`
2. Press **Play**


Four scenarios are available:

| Scenario | Description |
|---|---|
| `single_station` | One machine degrades; WIP builds upstream |
| `cascade` | Bottleneck propagates across 3+ stations |
| `intermittent` | Random stalls simulating mechanical issues |
| `shift_change` | Efficiency drop during operator handover |

### Train & Export Models

```bash
python train_lstm.py --data ./data
python train_isolation_forest.py --data ./data
python train_gnn.py --data ./data
python export_onnx.py --output ../Assets/Models/
```

---

## 🖥️ Running a Demo

### Live Hardware Demo

1. Ensure ESP32 devices are powered and connected to the broker
2. Launch Unity from `ManagerScene`
3. Navigate to **Dashboard Scene** — observe live KPIs
4. Introduce a physical bottleneck (slow one machine)
5. Watch the AI flag it within 1–2 inference cycles

### Simulation Demo (No Hardware)

1. Run `simulate_line.py` then `inject_scenarios.py` to generate data
2. Set broker to `localhost` and run a local Mosquitto instance replaying the CSV data
3. Launch Unity — the system behaves identically to live hardware

---

## 📊 Dashboard Features

| Component | Description |
|---|---|
| **Station Status Grid** | Color-coded per-machine health (green/yellow/red) |
| **WIP Flow Chart** | UILineChart showing WIP trend per station in real time |
| **Bottleneck Alert Panel** | AI ensemble output — station ID, confidence, recommended action |
| **Root Cause Indicator** | GNN output highlighting the causal machine vs downstream victims |
| **Live Clock** | Synchronized factory time overlay |
| **Efficiency Column Chart** | Per-station efficiency vs SMV target |

---

## 📐 Key Design Decisions

**Why Unity for the Digital Twin?**  
Unity provides a real-time render loop, native ONNX inference via Sentis, and a mature UI toolkit — removing the need for a separate visualization server. Everything runs in one process.

**Why ONNX for AI models?**  
ONNX models are runtime-agnostic. Training happens in Python (PyTorch/scikit-learn), and the exported `.onnx` files run directly inside Unity with no Python dependency at runtime.

**Why three separate AI models instead of one?**  
Each model is specialized for a different signal type: sequential (LSTM), distributional (Isolation Forest), and structural/graph (GNN). An ensemble of specialized models outperforms a single general model on industrial time-series with causal structure.

**Why multi-scene architecture?**  
Separating Manager, Dashboard, and Stations scenes keeps the AI and MQTT logic decoupled from visualization. The ManagerScene persists independently — a crashed or reloaded UI scene never interrupts the data pipeline.

---

## 🧪 Tested Environment

| Component | Version / Spec |
|---|---|
| Unity | 2022.3.20f1 |
| AI Inference Engine | 1.4.0 |
| OS | Windows 11 |
| Broker | Mosquitto 2.0.18 |
| ESP32 Firmware | ESP-IDF v5.x |
| Python | 3.11 |

---

## 👤 Author

**Abdelrhman**  
Electronics & Communication Engineering — Cairo University  
NTI Digital Twin On-the-Job Training Program  
Embedded Systems Engineer · IoT & Digital Twin Developer

---

## 📄 License

This project was developed as part of the NTI graduation program.  
All rights reserved © 2026.
