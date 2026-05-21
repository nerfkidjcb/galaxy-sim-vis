import os
import gc
import h5py
import numpy as np
import pynbody

# Input and output paths
snap_folder = "./galaxy-sim-vis/GalaxyData/output_00186"
output_file = "./galaxy-sim-vis/GalaxyData/converted_data/galaxy_00186_full_plus.h5"
os.makedirs(os.path.dirname(output_file), exist_ok=True)

# Load the full RAMSES snapshot folder
print("Loading RAMSES snapshot folder...")
sim = pynbody.load(snap_folder)
sim.physical_units()  # convert all quantities to physical units

# Center on the main halo
print("Centering on main halo...")
pynbody.analysis.halo.center(sim.halos()[1])

# Extract 400 kpc sphere around galaxy center
# print("Extracting 400 kpc sphere cutout...")
# galaxy = sim[pynbody.filt.Sphere(pynbody.array.SimArray(400, units='kpc'))]
galaxy = sim

# Collect components
components = {}
if hasattr(galaxy, 'star') and len(galaxy.star) > 0:
    print(f"Loading {len(galaxy.star)} star particles...")
    # Force load all fields
    for key in galaxy.star.keys():
        _ = np.asarray(galaxy.star[key])
    # Force load derived fields
    print("  Force loading derived field: age")
    _ = np.asarray(galaxy.star['age'])
    print("  Force loading derived field: metal")
    _ = np.asarray(galaxy.star['metal'])
    print("  Force loading derived field: metal_ox")
    _ = np.asarray(galaxy.star['metal_ox'])
    components['stars'] = galaxy.star

if hasattr(galaxy, 'gas') and len(galaxy.gas) > 0:
    print(f"Loading {len(galaxy.gas)} gas particles...")
    for key in galaxy.gas.keys():
        _ = np.asarray(galaxy.gas[key])
    # Force load derived fields
    print("  Force loading derived field: temp")
    _ = np.asarray(galaxy.gas['temp'])
    print("  Force loading derived field: mass")
    _ = np.asarray(galaxy.gas['mass'])
    print("  Force loading derived field: metal")
    _ = np.asarray(galaxy.gas['metal'])
    components['gas'] = galaxy.gas

if hasattr(galaxy, 'dm') and len(galaxy.dm) > 0:
    print(f"Loading {len(galaxy.dm)} DM particles...")
    for key in galaxy.dm.keys():
        _ = np.asarray(galaxy.dm[key])
    # Force load derived fields
    print("  Force loading derived field: age")
    _ = np.asarray(galaxy.dm['age'])
    components['dm'] = galaxy.dm

# Write all components to HDF5
print(f"Writing data to {output_file} ...")
with h5py.File(output_file, "w") as f:
    for comp_name, comp in components.items():
        grp = f.create_group(comp_name)
        
        # Check and log spatial bounds
        if 'pos' in comp.keys():
            pos = np.asarray(comp['pos'])
            print(f"\n{comp_name.upper()} BOUNDS (kpc):")
            print(f"  X: [{pos[:,0].min():.2f}, {pos[:,0].max():.2f}]  range: {pos[:,0].max()-pos[:,0].min():.2f}")
            print(f"  Y: [{pos[:,1].min():.2f}, {pos[:,1].max():.2f}]  range: {pos[:,1].max()-pos[:,1].min():.2f}")
            print(f"  Z: [{pos[:,2].min():.2f}, {pos[:,2].max():.2f}]  range: {pos[:,2].max()-pos[:,2].min():.2f}")
            print(f"  Total particles: {len(pos)}")
        
        for key in comp.keys():
            try:
                data = np.asarray(comp[key])
                grp.create_dataset(key, data=data, compression="gzip", chunks=True)
            except Exception as e:
                print(f"Warning: could not save {key} for {comp_name}: {e}")

gc.collect()
print(f"✅ Galaxy cutout saved to {output_file}")
