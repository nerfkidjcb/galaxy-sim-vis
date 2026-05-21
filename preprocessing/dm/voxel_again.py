import h5py
import json
import numpy as np
from collections import defaultdict
from tqdm import tqdm


h5_file = "./galaxy-sim-vis/GalaxyData/converted_data/galaxy_00186_full_plus.h5"
output_json = "./galaxy-sim-vis/Assets/StreamingAssets/dm.data.json"

chunk_size = 25_000
voxel_size = 1.0
dm_max_per_voxel = 3
dm_sample_frac = 0.130842
precision = 3


def voxel_key(pos, voxel_size):
    return tuple((pos // voxel_size).astype(int))


def dm_colour_map():
    # Dark matter rendered as grey to contrast with white stars
    return (0.5, 0.5, 0.5, 0.5)


def stream_dm_to_json(path):
    # Open file and write streaming JSON array for dm entries to avoid large memory usage
    first = True
    voxel_counts = defaultdict(int)  # keep only counts per voxel

    with h5py.File(h5_file, "r") as f, open(path, "w", encoding="utf-8") as out_f:
        dm_pos = f["dm"]["pos"]
        dm_mass = f["dm"]["mass"]
        dm_opacity = f["dm"]["opacity"]
        # dm_age = f["dm"]["age"]
        n_dm = dm_pos.shape[0]

        out_f.write('{"dm":[')

        for start in tqdm(range(0, n_dm, chunk_size), desc="chunks"):
            end = min(start + chunk_size, n_dm)
            # process chunk without storing beyond what we need
            for i in range(start, end):
                pos = dm_pos[i]
                mass = dm_mass[i]
                opacity = dm_opacity[i]
                # age = dm_age[i]
                key = voxel_key(pos, voxel_size)

                # enforce per-voxel keep limit
                if voxel_counts[key] >= dm_max_per_voxel:
                    continue

                # global fractional sampling
                if dm_sample_frac < 1.0 and np.random.rand() > dm_sample_frac:
                    continue

                # accept this particle
                voxel_counts[key] += 1

                col = dm_colour_map()
                x, y, z = [round(float(v), precision) for v in pos]
                m = round(float(mass), precision)
                r, g, b, a = [round(float(v), precision) for v in col]

                entry = json.dumps(
                    {
                        "position": {"x": x, "y": y, "z": z},
                        "mass": m,
                        "opacity": round(float(opacity), precision),
                        "color": {"r": r, "g": g, "b": b, "a": a},
                        # "age": round(float(age), precision),
                        "size": 0.0,
                    },
                    separators=(",", ":"),
                    ensure_ascii=False,
                )
                if not first:
                    out_f.write(",")
                out_f.write(entry)
                first = False

        out_f.write("]}")

    return path


if __name__ == "__main__":
    out = stream_dm_to_json(output_json)
    print(f"DM JSON written to {out}")
