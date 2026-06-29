#!/usr/bin/env python3
"""
generate_lstm_scaler_json.py
============================
Run this script ONCE from your Python training environment.
It reads your saved sklearn StandardScaler and LabelEncoder objects
and writes the two JSON files that SentisLSTMInference.cs needs.

OUTPUT files (copy both to:  Assets/StreamingAssets/ ):
  scaler_params.json
  encoder_maps.json

USAGE:
  python generate_lstm_scaler_json.py --scaler path/to/scaler.pkl
                                      --encoders path/to/encoders.pkl
                                      --out ./output/

If you don't have .pkl files, see MANUAL MODE below.
"""

import argparse, json, os, sys
import numpy as np

# ── Categorical columns in the SAME ORDER as NormaliseFeatures() in C# ──
CATEGORICAL_COLS = [
    "experience_tier",
    "machine_type",
    "operation",
    "predicted_bottleneck_operation",
]
FEATURE_NAMES = [
    "age", "experience_tier", "experience_years", "shift_duration_hr",
    "hours_worked", "fatigue_level", "machine_type", "seq", "operation",
    "smv", "cy1", "cy2", "cy3", "cy4", "cy5",
    "avg_cycle_min", "target_units_hr", "capacity_per_hr",
    "efficiency_pct", "error_count", "defect_count", "absenteeism_days",
    "running_min_before", "inflow_rate_units_hr", "is_wip_pinch_point",
    "hours_to_fill_buffer", "predicted_bottleneck_seq",
    "predicted_bottleneck_operation", "bottleneck_capacity_per_hr",
    "pct_of_shift_to_critical_backlog",
]

def from_pkl(scaler_path, encoders_path, out_dir):
    import pickle
    with open(scaler_path,  'rb') as f: scaler   = pickle.load(f)
    with open(encoders_path,'rb') as f: encoders = pickle.load(f)

    scaler_json = {
        "feature_names": FEATURE_NAMES,
        "mean":  scaler.mean_.tolist(),
        "scale": scaler.scale_.tolist(),
    }
    write_json(scaler_json,  out_dir, "scaler_params.json")

    enc_json = {}
    if isinstance(encoders, dict):
        for col, enc in encoders.items():
            if hasattr(enc, 'classes_'):
                enc_json[col] = {cls: int(i) for i, cls in enumerate(enc.classes_)}
    write_json(enc_json, out_dir, "encoder_maps.json")


def from_dataframe(csv_path, out_dir):
    """Alternative: fit scaler on your training CSV directly."""
    import pandas as pd
    from sklearn.preprocessing import StandardScaler, LabelEncoder

    df = pd.read_csv(csv_path)
    print(f"Loaded {len(df)} rows from {csv_path}")

    enc_json = {}
    for col in CATEGORICAL_COLS:
        if col in df.columns:
            le = LabelEncoder()
            df[col] = le.fit_transform(df[col].astype(str))
            enc_json[col] = {cls: int(i) for i, cls in enumerate(le.classes_)}

    # Select only the 30 LSTM features (in exact order)
    available = [c for c in FEATURE_NAMES if c in df.columns]
    missing   = [c for c in FEATURE_NAMES if c not in df.columns]
    if missing:
        print(f"WARNING: {len(missing)} features missing from CSV: {missing}")
        for m in missing:
            df[m] = 0.0

    X = df[FEATURE_NAMES].astype(float).fillna(0).values
    scaler = StandardScaler()
    scaler.fit(X)

    scaler_json = {
        "feature_names": FEATURE_NAMES,
        "mean":  scaler.mean_.tolist(),
        "scale": scaler.scale_.tolist(),
    }
    write_json(scaler_json,  out_dir, "scaler_params.json")
    write_json(enc_json,     out_dir, "encoder_maps.json")
    print(f"Mean sample: {scaler.mean_[:5]}")
    print(f"Scale sample: {scaler.scale_[:5]}")


def manual_identity(out_dir):
    """Writes identity scaler (mean=0, scale=1) as a safe placeholder.
    The model will receive raw features — outputs will be less accurate
    but the system will run without crashing."""
    scaler_json = {
        "feature_names": FEATURE_NAMES,
        "mean":  [0.0] * len(FEATURE_NAMES),
        "scale": [1.0] * len(FEATURE_NAMES),
    }
    enc_json = {
        "experience_tier":                {"junior":0, "mid":1, "senior":2},
        "machine_type":                   {"lockstitch":0, "overlock":1, "flatlock":2, "button":3},
        "operation":                      {"sewing":0, "cutting":1, "finishing":2, "inspection":3},
        "predicted_bottleneck_operation": {"sewing":0, "cutting":1, "finishing":2, "inspection":3},
    }
    write_json(scaler_json, out_dir, "scaler_params.json")
    write_json(enc_json,    out_dir, "encoder_maps.json")
    print("Identity scaler written (placeholder — replace with real scaler).")


def write_json(data, out_dir, filename):
    os.makedirs(out_dir, exist_ok=True)
    path = os.path.join(out_dir, filename)
    with open(path, 'w') as f:
        json.dump(data, f, indent=2)
    print(f"Written: {path}")


if __name__ == '__main__':
    p = argparse.ArgumentParser()
    p.add_argument('--scaler',   help='Path to scaler .pkl')
    p.add_argument('--encoders', help='Path to encoders .pkl')
    p.add_argument('--csv',      help='Path to training CSV (alternative to pkl)')
    p.add_argument('--out',      default='./StreamingAssets', help='Output directory')
    p.add_argument('--identity', action='store_true',
                   help='Write identity scaler (placeholder, no pkl/csv needed)')
    args = p.parse_args()

    if args.identity:
        manual_identity(args.out)
    elif args.csv:
        from_dataframe(args.csv, args.out)
    elif args.scaler and args.encoders:
        from_pkl(args.scaler, args.encoders, args.out)
    else:
        print("No mode specified. Running identity scaler as placeholder...")
        manual_identity(args.out)
        print()
        print("Re-run with one of:")
        print("  --csv your_training_data.csv")
        print("  --scaler scaler.pkl --encoders encoders.pkl")
        print("  --identity   (placeholder, no accuracy guarantee)")
