import h5py
import json
import sys
import os

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
from sampling_utils import sample_list_chunked

DEFAULT_H5 = "./galaxy-sim-vis/GalaxyData/converted_data/galaxy_00186_full_plus.h5"
DEFAULT_OUTPUT = "./galaxy-sim-vis/Assets/StreamingAssets/stars_nth_mid.data.json"
CHUNK_SIZE = 100_000


def star_colour_map(mass, opacity):
    r = min(1.0, 0.5 + 0.5 * (mass / 10.0))
    g = min(1.0, 0.5 + 0.5 * (mass / 10.0))
    b = 0.0
    return (r, g, b, float(opacity))


def sequential_sample(h5_file, output_file, n):
    """Sample every nth star particle from HDF5 using chunked iteration."""
    os.makedirs(os.path.dirname(output_file), exist_ok=True)

    def particle_generator():
        with h5py.File(h5_file, "r") as f:
            stars_group = f["stars"]
            star_pos = stars_group["pos"]
            star_vel = stars_group["vel"]
            star_mass = stars_group["mass"]
            star_age = stars_group["age"]
            star_opacity = (
                stars_group["opacity"] if "opacity" in stars_group else None
            )
            star_metal = stars_group["metal"]
            star_metal_ox = stars_group["metal_ox"]
            total = star_pos.shape[0]

            for start in range(0, total, CHUNK_SIZE):
                end = min(start + CHUNK_SIZE, total)
                pos_chunk = star_pos[start:end]
                vel_chunk = star_vel[start:end]
                mass_chunk = star_mass[start:end]
                age_chunk = star_age[start:end]
                opacity_chunk = (
                    star_opacity[start:end] if star_opacity is not None else None
                )
                metal_chunk = star_metal[start:end]
                metal_ox_chunk = star_metal_ox[start:end]

                for i in range(len(pos_chunk)):
                    yield {
                        "pos": pos_chunk[i],
                        "vel": vel_chunk[i],
                        "mass": mass_chunk[i],
                        "age": age_chunk[i],
                        "opacity": opacity_chunk[i] if opacity_chunk is not None else 1.0,
                        "metal": metal_chunk[i],
                        "metal_ox": metal_ox_chunk[i],
                    }

    sampled_particles = sample_list_chunked(particle_generator(), n)

    stars_data = []
    sample_count = 0
    for particle in sampled_particles:
        x, y, z = (float(v) for v in particle["pos"])
        vx, vy, vz = (float(v) for v in particle["vel"])
        m = float(particle["mass"])
        r, g, b, a = star_colour_map(m, float(particle["opacity"]))

        stars_data.append(
            {
                "position": {"x": x, "y": y, "z": z},
                "velocity": {"x": vx, "y": vy, "z": vz},
                "mass": m,
                "age": float(particle["age"]),
                "opacity": float(particle["opacity"]),
                "metal": float(particle["metal"]),
                "metal_ox": float(particle["metal_ox"]),
                "color": {"r": r, "g": g, "b": b, "a": a},
                "size": 0.0,
            }
        )
        sample_count += 1

    with open(output_file, "w", encoding="utf-8") as f:
        json.dump({"stars": stars_data}, f, indent=4)

    print(f"Saved every {n}th star particle ({sample_count} samples) to {output_file}")


if __name__ == "__main__":
    n = int(sys.argv[1]) if len(sys.argv) > 1 else 25
    h5_path = sys.argv[2] if len(sys.argv) > 2 else DEFAULT_H5
    out_path = sys.argv[3] if len(sys.argv) > 3 else DEFAULT_OUTPUT

    sequential_sample(h5_path, out_path, n)