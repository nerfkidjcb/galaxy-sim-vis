# sph stuff here instead of in shader in unity
import json
import math
import os
from collections import defaultdict

import h5py
import numpy as np

DEFAULT_INPUT = "./galaxy-sim-vis/GalaxyData/converted_data/galaxy_00186_full_plus.h5"
DEFAULT_OUTPUT = (
    "./galaxy-sim-vis/GalaxyData/converted_data/galaxy_00186_full_plus_opacity.h5"
)


def _sph_cubic_kernel_3d(r, h):
    """3D cubic spline SPH kernel with support radius 2h."""
    if h <= 0:
        return 0.0

    q = r / h
    if q >= 2.0:
        return 0.0

    sigma = 1.0 / (math.pi * (h**3))
    if q < 1.0:
        return sigma * (1.0 - 1.5 * q * q + 0.75 * q * q * q)
    return sigma * (0.25 * ((2.0 - q) ** 3))


def _estimate_h(pos, scale):
    """Estimate a global smoothing length from particle number density."""
    n = pos.shape[0]
    if n < 2:
        return 1.0

    mins = np.min(pos, axis=0)
    maxs = np.max(pos, axis=0)
    extents = np.maximum(maxs - mins, 1e-6)
    volume = float(extents[0] * extents[1] * extents[2])
    mean_spacing = (volume / max(n, 1)) ** (1.0 / 3.0)
    return max(scale * mean_spacing, 1e-6)


def _component_group_name(h5f, component):
    aliases = {
        "gas": ["gas"],
        "stars": ["stars", "star"],
        "dm": ["dm"],
    }
    for name in aliases.get(component, [component]):
        if name in h5f:
            return name
    return None


def _compute_opacity_for_group(
    group,
    density_percentiles=(5.0, 95.0),
):
    if "pos" not in group or "mass" not in group:
        raise ValueError(f"Group '{group.name}' must contain 'pos' and 'mass' datasets")

    pos = group["pos"][:]
    mass = group["mass"][:]
    n = pos.shape[0]
    if n == 0:
        return np.zeros(0, dtype=np.float32)

    h = _estimate_h(pos, scale=2.0)
    cell_size = h
    mins = np.min(pos, axis=0)

    # Assign particles to integer grid cells.
    cell_idx = np.floor((pos - mins) / cell_size).astype(np.int64)

    cell_mass = defaultdict(float)
    for i in range(n):
        key = (int(cell_idx[i, 0]), int(cell_idx[i, 1]), int(cell_idx[i, 2]))
        cell_mass[key] += float(mass[i])

    # Precompute kernel weights for neighbor offsets (support radius = 2h).
    offsets = []
    for dx in range(-2, 3):
        for dy in range(-2, 3):
            for dz in range(-2, 3):
                r = math.sqrt(dx * dx + dy * dy + dz * dz) * cell_size
                w = _sph_cubic_kernel_3d(r, h)
                if w > 0.0:
                    offsets.append((dx, dy, dz, w))

    cell_density = {}
    for key in cell_mass.keys():
        x, y, z = key
        rho = 0.0
        for dx, dy, dz, w in offsets:
            neighbor = (x + dx, y + dy, z + dz)
            m = cell_mass.get(neighbor)
            if m is not None:
                rho += m * w
        cell_density[key] = rho

    # Map smoothed cell density back to each particle.
    particle_density = np.zeros(n, dtype=np.float64)
    for i in range(n):
        key = (int(cell_idx[i, 0]), int(cell_idx[i, 1]), int(cell_idx[i, 2]))
        particle_density[i] = cell_density.get(key, 0.0)

    safe_density = np.maximum(particle_density, 1e-30)
    log_density = np.log10(safe_density)

    p_low, p_high = np.percentile(log_density, density_percentiles)
    if p_high <= p_low:
        opacity = np.zeros(n, dtype=np.float32)
    else:
        opacity = ((log_density - p_low) / (p_high - p_low)).astype(np.float32)
        opacity = np.clip(opacity, 0.0, 1.0)

    return opacity


def add_sph_opacity(
    input_file,
    output_file,
    components=("gas", "stars", "dm"),
):
    """Copy input HDF5 and add an opacity dataset for requested components."""
    print(f"Input:  {input_file}")
    print(f"Output: {output_file}")
    output_dir = os.path.dirname(output_file) or "."

    with h5py.File(input_file, "r") as infile, h5py.File(output_file, "w") as outfile:
        # Copy everything first; then overwrite/create opacity datasets where needed.
        for key in infile.keys():
            infile.copy(infile[key], outfile, name=key)

        for comp in components:
            group_name = _component_group_name(outfile, comp)
            if group_name is None:
                print(f"Skipping {comp}: group not found")
                continue

            group = outfile[group_name]
            print(f"Computing SPH opacity for '{group_name}'...")
            original_opacity = group["opacity"][:] if "opacity" in group else np.zeros(0, dtype=np.float32)
            opacity = _compute_opacity_for_group(group)

            if "opacity" in group:
                del group["opacity"]

            group.create_dataset(
                "opacity",
                data=opacity,
                compression="gzip",
                chunks=True,
            )

            original_list_path = os.path.join(output_dir, f"{group_name}_original_opacity_values.json")
            with open(original_list_path, "w", encoding="utf-8") as f:
                json.dump(original_opacity.tolist(), f)

            new_csv_path = os.path.join(output_dir, f"{group_name}_new_opacity.csv")
            np.savetxt(new_csv_path, opacity, delimiter=",", fmt="%.8f")

            print(
                f"  Added opacity to '{group_name}' "
                f"(min={float(np.min(opacity)):.3f}, max={float(np.max(opacity)):.3f})"
            )
            print(f"  Saved original opacity list: {original_list_path}")
            print(f"  Saved new opacity CSV: {new_csv_path}")

    print("Opacity enrichment complete")


if __name__ == "__main__":
    import sys

    src = sys.argv[1] if len(sys.argv) > 1 else DEFAULT_INPUT
    dst = sys.argv[2] if len(sys.argv) > 2 else DEFAULT_OUTPUT
    add_sph_opacity(src, dst)
