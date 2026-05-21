import h5py
import json
import numpy as np
from collections import defaultdict
from tqdm import tqdm

h5_file = "../../galaxy-sim-vis/GalaxyData/converted_data/galaxy_00186_full.h5"
output_json = "../../galaxy-sim-vis/Assets/StreamingAssets/gas.data.json"

chunk_size = 50_000
voxel_size = 1.0
gas_max_per_voxel = 3
gas_sample_frac = 0.130842
precision = 3

def voxel_key(pos, voxel_size):
    return tuple((pos // voxel_size).astype(int))

def gas_colour_map(metallicity):
    r = min(1.0, metallicity)
    g = min(1.0, 1.0 - abs(metallicity - 0.5)*2)
    b = min(1.0, 1.0 - metallicity)
    return (r, g, b, 1.0) # TODO work out alpha based on density

def stream_gas_to_json(path):
    # Open file and write streaming JSON array for gas entries to avoid large memory usage
    first = True
    voxel_counts = defaultdict(int)  # keep only counts per voxel

    with h5py.File(h5_file, "r") as f, open(path, 'w', encoding='utf-8') as out_f:
        gas_pos = f["gas"]["pos"]
        gas_mass = f["gas"]["mass"]
        gas_metal = f["gas"]["metal"]
        n_gas = gas_pos.shape[0]

        out_f.write('{"gas":[')

        for start in tqdm(range(0, n_gas, chunk_size), desc='chunks'):
            end = min(start + chunk_size, n_gas)
            # process chunk without storing beyond what we need
            for i in range(start, end):
                pos = gas_pos[i]
                mass = gas_mass[i]
                metal = gas_metal[i]
                key = voxel_key(pos, voxel_size)

                # enforce per-voxel keep limit
                if voxel_counts[key] >= gas_max_per_voxel:
                    continue

                # global fractional sampling
                if gas_sample_frac < 1.0 and np.random.rand() > gas_sample_frac:
                    continue

                # accept this cell
                voxel_counts[key] += 1

                col = gas_colour_map(metal)
                x, y, z = [round(float(v), precision) for v in pos]
                m = round(float(mass), precision)
                r, g, b, a = [round(float(v), precision) for v in col]

                entry = json.dumps([x, y, z, m, r, g, b, a], separators=(',', ':'), ensure_ascii=False)
                if not first:
                    out_f.write(',')
                out_f.write(entry)
                first = False

        out_f.write(']}')

    return path


if __name__ == '__main__':
    out = stream_gas_to_json(output_json)
    print(f"Gas JSON written to {out}")
