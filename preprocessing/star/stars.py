import h5py
import json
import numpy as np
from collections import defaultdict

h5_file = "./galaxy-sim-vis/GalaxyData/converted_data/galaxy_00186_full_plus.h5"
output_json = "./galaxy-sim-vis/Assets/StreamingAssets/stars.data.json"

chunk_size = 50_000
voxel_size = 1.0
max_per_voxel = 5


def voxel_key(pos, voxel_size):
    return tuple((pos // voxel_size).astype(int))


def star_colour_map(mass):
    r = min(1.0, 0.5 + 0.5 * (mass / 10.0))
    g = min(1.0, 0.5 + 0.5 * (mass / 10.0))
    b = 0.0
    return (r, g, b, 1.0)


out_data = {"stars": []}

with h5py.File(h5_file, "r") as f:
    star_pos = f["stars"]["pos"]
    star_vel = f["stars"]["vel"]
    star_mass = f["stars"]["mass"]
    star_age = f["stars"]["age"]
    # star_opacity = f["stars"]["opacity"]
    n_stars = star_pos.shape[0]

    voxel_map_stars = defaultdict(list)
    for start in range(0, n_stars, chunk_size):
        end = min(start + chunk_size, n_stars)
        for i in range(end - start):
            pos = star_pos[start + i]
            vel = star_vel[start + i]
            mass = star_mass[start + i]
            age = star_age[start + i]
            # opacity = star_opacity[start + i]
            key = voxel_key(pos, voxel_size)
            voxel_map_stars[key].append((pos, vel, mass, age))

    for key, stars in voxel_map_stars.items():
        stars = np.array(stars, dtype=object)
        n_in_voxel = len(stars)
        idx = np.random.choice(
            n_in_voxel, min(n_in_voxel, max_per_voxel), replace=False
        )
        selected = stars[idx]

        for pos, vel, mass, age in selected:
            out_data["stars"].append(
                {
                    "position": {
                        "x": float(pos[0]),
                        "y": float(pos[1]),
                        "z": float(pos[2]),
                    },
                    "velocity": {
                        "x": float(vel[0]),
                        "y": float(vel[1]),
                        "z": float(vel[2]),
                    },
                    "color": {
                        "r": star_colour_map(mass)[0],
                        "g": star_colour_map(mass)[1],
                        "b": star_colour_map(mass)[2],
                        "a": 1.0,
                    },
                    "age": float(age),
                    "opacity": 1.0,  # placeholder opacity
                    "size": 0.0,  # placeholder size
                }
            )

with open(output_json, "w", encoding="utf-8") as f:
    json.dump(out_data, f, separators=(",", ":"), ensure_ascii=False)

print(f"Stars JSON written to {output_json}")
