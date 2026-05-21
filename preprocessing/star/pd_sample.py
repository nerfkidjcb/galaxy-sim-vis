import h5py
import json
import sys
import os
import numpy as np

DEFAULT_H5 = "./galaxy-sim-vis/GalaxyData/converted_data/galaxy_00186_full_plus_opacity.h5"
DEFAULT_OUTPUT = "./galaxy-sim-vis/Assets/StreamingAssets/stars_pd.data.json"


def star_colour_map(mass, opacity):
    r = min(1.0, 0.5 + 0.5 * (mass / 10.0))
    g = min(1.0, 0.5 + 0.5 * (mass / 10.0))
    b = 0.0
    return (r, g, b, float(opacity))


def poisson_disk_sample(
    positions,
    min_distance,
    max_samples=None,
    random_seed=42,
):
    """Fast Poisson disk sampling using a 3D spatial hash grid."""
    if len(positions) == 0:
        return np.array([], dtype=int)

    if min_distance <= 0.0:
        raise ValueError("min_distance must be > 0")

    # Cell width chosen so one cell can hold at most one accepted point.
    cell_size = float(min_distance) / np.sqrt(3.0)
    inv_cell_size = 1.0 / cell_size

    # Shift positions to non-negative grid coordinates.
    mins = positions.min(axis=0)

    selected_indices = []
    selected_positions = []
    grid = {}

    candidate_indices = np.arange(len(positions), dtype=np.int64)
    rng = np.random.default_rng(random_seed)
    rng.shuffle(candidate_indices)

    min_distance_sq = float(min_distance) * float(min_distance)

    # Neighboring cells to check; with this cell size, +/-2 is sufficient in 3D.
    neighbor_offsets = [
        (dx, dy, dz)
        for dx in range(-2, 3)
        for dy in range(-2, 3)
        for dz in range(-2, 3)
    ]

    for idx in candidate_indices:
        if max_samples is not None and len(selected_indices) >= max_samples:
            break

        if idx > 0 and idx % 500000 == 0:
            print(
                f"  poisson progress: tested {idx}/{len(candidate_indices)}, "
                f"selected {len(selected_indices)}"
            )

        pos = positions[idx]

        gx, gy, gz = np.floor((pos - mins) * inv_cell_size).astype(np.int64)
        cell = (int(gx), int(gy), int(gz))

        is_valid = True
        for dx, dy, dz in neighbor_offsets:
            ncell = (cell[0] + dx, cell[1] + dy, cell[2] + dz)
            if ncell not in grid:
                continue

            neighbor_sel_idx = grid[ncell]
            d = pos - selected_positions[neighbor_sel_idx]
            if float(np.dot(d, d)) < min_distance_sq:
                is_valid = False
                break

        if is_valid:
            grid[cell] = len(selected_indices)
            selected_indices.append(int(idx))
            selected_positions.append(pos)

    return np.array(selected_indices, dtype=int)


def sequential_pd_sample(
    h5_file,
    output_file,
    distance_threshold=2.0,
    max_samples=None,
):
    os.makedirs(os.path.dirname(output_file), exist_ok=True)

    print(f"Loading star data from {h5_file}...")
    with h5py.File(h5_file, "r") as f:
        stars_group = f["stars"]
        positions = stars_group["pos"][:]
        velocities = stars_group["vel"][:]
        masses = stars_group["mass"][:]
        ages = stars_group["age"][:]
        metals = stars_group["metal"][:]
        metals_ox = stars_group["metal_ox"][:]
        opacities = (
            stars_group["opacity"][:] 
            if "opacity" in stars_group 
            else np.ones(len(positions))
        )

    print(f"Running Poisson disk sampling (min_distance={distance_threshold})...")
    selected_indices = poisson_disk_sample(
        positions,
        min_distance=distance_threshold,
        max_samples=max_samples,
    )

    print(f"Sampled {len(selected_indices)} stars from {len(positions)} total")

    # Build output JSON
    stars_data = []
    for idx in selected_indices:
        x, y, z = (float(v) for v in positions[idx])
        vx, vy, vz = (float(v) for v in velocities[idx])
        m = float(masses[idx])
        r, g, b, a = star_colour_map(m, float(opacities[idx]))

        stars_data.append(
            {
                "position": {"x": x, "y": y, "z": z},
                "velocity": {"x": vx, "y": vy, "z": vz},
                "mass": m,
                "age": float(ages[idx]),
                "opacity": float(opacities[idx]),
                "metal": float(metals[idx]),
                "metal_ox": float(metals_ox[idx]),
                "color": {"r": r, "g": g, "b": b, "a": a},
                "size": 0.0,
            }
        )

    with open(output_file, "w", encoding="utf-8") as f:
        json.dump({"stars": stars_data}, f, indent=4)

    print(f"Saved {len(stars_data)} sampled stars to {output_file}")


if __name__ == "__main__":
    distance_threshold = float(sys.argv[1]) if len(sys.argv) > 1 else 2.0
    h5_path = sys.argv[2] if len(sys.argv) > 2 else DEFAULT_H5
    out_path = sys.argv[3] if len(sys.argv) > 3 else DEFAULT_OUTPUT
    max_samples = int(sys.argv[4]) if len(sys.argv) > 4 else None

    sequential_pd_sample(
        h5_path,
        out_path,
        distance_threshold,
        max_samples=max_samples,
    )
