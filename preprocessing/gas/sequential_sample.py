import h5py
import json
import sys
import os
import math

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
from sampling_utils import sample_list_chunked

DEFAULT_H5 = "./galaxy-sim-vis/GalaxyData/converted_data/galaxy_00186_full_plus.h5"
DEFAULT_OUTPUT = "./galaxy-sim-vis/Assets/StreamingAssets/gas_nth_mid.data.json"
CHUNK_SIZE = 100_000


def gas_colour_map(metallicity, opacity, vmin, vmax):
    m = max(vmin, min(vmax, metallicity))

    # log-scale to spread values
    logm = math.log10(m)
    logmin = math.log10(vmin)
    logmax = math.log10(vmax)
    x = (logm - logmin) / (logmax - logmin)
    x = max(0.0, min(1.0, x))

    # optional extra contrast
    x = x**0.7

    # interpolate from dark blue to light blue
    r = (1 - x) * 0.0 + x * 0.3  # small rise in red
    g = (1 - x) * 0.0 + x * 0.7  # bigger rise in green
    b = (1 - x) * 0.3 + x * 1.0  # blue goes from dim to bright

    return (r, g, b, float(opacity))


def sequential_sample(h5_file, output_file, n):
    """Sample every nth gas particle from HDF5 file using chunked iteration for memory efficiency."""
    os.makedirs(os.path.dirname(output_file), exist_ok=True)

    def particle_generator():
        """Generator that yields particle dicts from HDF5 file."""
        with h5py.File(h5_file, "r") as f:
            gas_group = f["gas"]
            gas_pos = gas_group["pos"]
            gas_mass = gas_group["mass"]
            gas_metal = gas_group["metal"]
            gas_temperature = gas_group["temp"]
            gas_opacity = gas_group["opacity"] if "opacity" in gas_group else None
            total = gas_pos.shape[0]

            # Read in chunks to avoid loading entire dataset
            for start in range(0, total, CHUNK_SIZE):
                end = min(start + CHUNK_SIZE, total)
                pos_chunk = gas_pos[start:end]
                mass_chunk = gas_mass[start:end]
                metal_chunk = gas_metal[start:end]
                temp_chunk = gas_temperature[start:end]
                opacity_chunk = gas_opacity[start:end] if gas_opacity is not None else None

                for i in range(len(pos_chunk)):
                    yield {
                        "pos": pos_chunk[i],
                        "mass": mass_chunk[i],
                        "metal": metal_chunk[i],
                        "temperature": temp_chunk[i],
                        "opacity": opacity_chunk[i] if opacity_chunk is not None else 1.0,
                    }

    # Sample every nth particle using memory-efficient generator
    sampled_particles = sample_list_chunked(particle_generator(), n)

    # Apply gas colour mapping and format for JSON
    gas_data = []
    sample_count = 0
    for particle in sampled_particles:
        col = gas_colour_map(
            float(particle["metal"]),
            float(particle["opacity"]),
            1e-4,
            1e-1,
        )
        x, y, z = (float(v) for v in particle["pos"])
        m = float(particle["mass"])
        r, g, b, a = (float(v) for v in col)

        gas_data.append(
            {
                "position": {"x": x, "y": y, "z": z},
                "mass": m,
                "color": {"r": r, "g": g, "b": b, "a": a},
                "temperature": float(particle["temperature"]),
                "opacity": float(particle["opacity"]),
                "size": 0.0,
            }
        )
        sample_count += 1

    # Save to JSON
    with open(output_file, "w", encoding="utf-8") as f:
        json.dump({"gas": gas_data}, f, indent=4)

    print(f"Saved every {n}th gas particle ({sample_count} samples) to {output_file}")


if __name__ == "__main__":
    n = int(sys.argv[1]) if len(sys.argv) > 1 else 250
    h5_path = sys.argv[2] if len(sys.argv) > 2 else DEFAULT_H5
    out_path = sys.argv[3] if len(sys.argv) > 3 else DEFAULT_OUTPUT

    sequential_sample(h5_path, out_path, n)
