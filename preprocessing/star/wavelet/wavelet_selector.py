import json
import os

import h5py
import numpy as np

from star.wavelet.wavelet_features_core import (
    compute_e3nn_wavelet_features_and_select,
    visualise_solid_harmonics_basis,
)


def write_selected_stars_json(
    input_h5,
    selected,
    output_json,
):
    """Write selected stars from HDF5 to the runtime JSON format."""
    with h5py.File(input_h5, "r") as f:
        stars = f["stars"]
        required = ["pos", "vel", "mass", "age", "opacity", "metal", "metal_ox"]
        missing = [name for name in required if name not in stars]
        if missing:
            raise KeyError(
                "Missing required star datasets for wavelet export: "
                + ", ".join(missing)
            )

        pos = stars["pos"][:]
        vel = stars["vel"][:]
        mass = stars["mass"][:]
        age = stars["age"][:]
        opacity = stars["opacity"][:]
        metal = stars["metal"][:]
        metal_ox = stars["metal_ox"][:]

    selected_indices = np.where(selected)[0]
    out_stars = []
    for i in selected_indices:

        # same colour mapping as previously, will get overidden by unity stuff anyway
        r = float(min(1.0, 0.5 + 0.5 * (mass[i] / 10.0)))
        g = float(min(1.0, 0.5 + 0.5 * (mass[i] / 10.0)))
        b = 0.0
        a = float(opacity[i])

        out_stars.append(
            {
                "position": {
                    "x": float(pos[i, 0]),
                    "y": float(pos[i, 1]),
                    "z": float(pos[i, 2]),
                },
                "velocity": {
                    "x": float(vel[i, 0]),
                    "y": float(vel[i, 1]),
                    "z": float(vel[i, 2]),
                },
                "mass": float(mass[i]),
                "age": float(age[i]),
                "opacity": float(opacity[i]),
                "metal": float(metal[i]),
                "metal_ox": float(metal_ox[i]),
                "color": {"r": r, "g": g, "b": b, "a": a},
                "size": 0.0,
            }
        )

    payload = {
        "metadata": {
            "method": "e3nn_wavelet_scattering_selection",
            "input": input_h5,
            "selected_stars": int(np.sum(selected)),
        },
        "stars": out_stars,
    }

    os.makedirs(os.path.dirname(output_json), exist_ok=True)
    with open(output_json, "w", encoding="utf-8") as f:
        json.dump(payload, f, indent=2)

    print(
        f"Wrote selected stars JSON: {np.sum(selected)}/{len(selected)} stars "
        f"to {output_json}."
    )


def extract_wavelet_spin_tails(
    input_h5,
    output_json,
    radial_shells,
    percentile,
    l_max,
    device,
    max_input_stars,
    random_seed,
):

    print(f"Loading star data from {input_h5}...")
    with h5py.File(input_h5, "r") as f:
        stars = f["stars"]
        pos = stars["pos"][:]
        masses = stars["mass"][:] if "mass" in stars else None

    total_stars = pos.shape[0]
    working_indices = np.arange(total_stars, dtype=np.int64)

    if total_stars > max_input_stars:
        # random sample a bit if too big
        rng = np.random.default_rng(random_seed)
        working_indices = rng.choice(total_stars, size=max_input_stars, replace=False)
        working_indices.sort()
        pos_work = pos[working_indices]
        masses_work = masses[working_indices] if masses is not None else None
        print(
            f"Prefiltered stars for wavelets: {len(working_indices)}/{total_stars} "
            f"(seed={random_seed})"
        )
    else:
        pos_work = pos
        masses_work = masses

    print(
        f"Computing e3nn solid harmonic wavelet features for {pos_work.shape[0]} stars..."
    )

    try:
        visualise_solid_harmonics_basis(
            l_max=l_max,
            n_radial=radial_shells,
            patch_radius=0.08,
            output_dir=os.path.join(os.path.dirname(output_json), "wavelet_basis_vis"),
        )
    except Exception as exc:
        print(f"Skipping solid harmonic visualisation: {exc}")

    selected_work, features_work = compute_e3nn_wavelet_features_and_select(
        pos=pos_work,
        masses=masses_work,
        grid_size=32,
        kernel_sigma=None,
        l_max=l_max,
        n_radial=radial_shells, # will be between 2 and 3
        patch_radius=0.08,
        device=device,
        percentile=percentile,
    )

    selected = np.zeros(total_stars, dtype=bool)
    features = np.zeros(total_stars, dtype=np.float32)
    selected[working_indices] = selected_work
    features[working_indices] = features_work

    n_selected = np.sum(selected)
    n_selected_work = np.sum(selected_work)
    print(
        f"Selected {n_selected}/{total_stars} stars total "
        f"({n_selected_work}/{len(working_indices)} inside wavelet subset, "
        f">{percentile:.0f}th percentile)"
    )

    print(f"Writing selected stars to {output_json}...")
    write_selected_stars_json(input_h5, selected, output_json)

    print("Wavelet feature stats:")
    print(f"  Min: {features.min():.4f}")
    print(f"  Max: {features.max():.4f}")
    print(f"  Mean: {features.mean():.4f}")
    print(f"  Threshold: {np.percentile(features_work, percentile):.4f}")
