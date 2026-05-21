import h5py
import json
import sys
import os

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
from sampling_utils import sample_list_chunked

DEFAULT_H5 = "./galaxy-sim-vis/GalaxyData/converted_data/galaxy_00186_full_plus.h5"
DEFAULT_OUTPUT = "./galaxy-sim-vis/Assets/StreamingAssets/dm_nth_mid.data.json"
CHUNK_SIZE = 100_000


def dm_colour_map(opacity):
    return (0.5, 0.5, 0.5, float(opacity))


def sequential_sample(h5_file, output_file, n):
    """Sample every nth DM particle from HDF5 using chunked iteration."""
    os.makedirs(os.path.dirname(output_file), exist_ok=True)

    def particle_generator():
        with h5py.File(h5_file, "r") as f:
            dm_group = f["dm"]
            dm_pos = dm_group["pos"]
            dm_mass = dm_group["mass"]
            dm_age = dm_group["age"]
            dm_opacity = dm_group["opacity"] if "opacity" in dm_group else None
            total = dm_pos.shape[0]

            for start in range(0, total, CHUNK_SIZE):
                end = min(start + CHUNK_SIZE, total)
                pos_chunk = dm_pos[start:end]
                mass_chunk = dm_mass[start:end]
                age_chunk = dm_age[start:end]
                opacity_chunk = dm_opacity[start:end] if dm_opacity is not None else None

                for i in range(len(pos_chunk)):
                    yield {
                        "pos": pos_chunk[i],
                        "mass": mass_chunk[i],
                        "age": age_chunk[i], 
                        "opacity": opacity_chunk[i] if opacity_chunk is not None else 1.0,
                    }

    sampled_particles = sample_list_chunked(particle_generator(), n)

    dm_data = []
    sample_count = 0
    for particle in sampled_particles:
        x, y, z = (float(v) for v in particle["pos"])
        m = float(particle["mass"])
        age = float(particle["age"])
        r, g, b, alpha = dm_colour_map(float(particle["opacity"]))

        dm_data.append(
            {
                "position": {"x": x, "y": y, "z": z},
                "mass": m,
                "age": age,
                "opacity": float(particle["opacity"]),
                "color": {"r": r, "g": g, "b": b, "a": alpha},
                "size": 0.0,
            }
        )
        sample_count += 1

    with open(output_file, "w", encoding="utf-8") as f:
        json.dump({"dm": dm_data}, f, indent=4)

    print(f"Saved every {n}th dark matter particle ({sample_count} samples) to {output_file}")


if __name__ == "__main__":
    n = int(sys.argv[1]) if len(sys.argv) > 1 else 50
    h5_path = sys.argv[2] if len(sys.argv) > 2 else DEFAULT_H5
    out_path = sys.argv[3] if len(sys.argv) > 3 else DEFAULT_OUTPUT

    sequential_sample(h5_path, out_path, n)
