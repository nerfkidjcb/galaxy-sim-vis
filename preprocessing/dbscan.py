import hdbscan
import numpy as np
import h5py
import json
import os
import math


def hdbscan_downsample_indices(X, min_cluster_size, min_samples, keep_noise, use_medoid):
    clusterer = hdbscan.HDBSCAN(
        min_cluster_size=min_cluster_size,
        min_samples=min_samples,
        # cluster_selection_epsilon=cluster_epsilon,  # Like DBSCAN eps
        cluster_selection_method='eom'  # "excess of mass" - picks natural centers
    )
    labels = clusterer.fit_predict(X)
    
    print(f"HDBSCAN fit complete. Found {len(np.unique(labels))} clusters")
    print(f"Selecting medoids from {len(np.unique(labels[labels>=0]))} clusters...")

    
    unique_labels = np.unique(labels[labels >= 0])  # cluster labels only
    
    selected_indices = []
    for lab in unique_labels:
        cluster_mask = labels == lab
        cluster_indices = np.where(cluster_mask)[0]  # global indices for this cluster
        cluster_points = X[cluster_mask]
        
        if use_medoid:
            centroid = cluster_points.mean(axis=0)
            medoid_idx = np.argmin(np.sum((cluster_points - centroid)**2, axis=1))
            global_medoid_idx = cluster_indices[medoid_idx]
            selected_indices.append(global_medoid_idx)
        else:
            # use first point in cluster as representative
            selected_indices.append(cluster_indices[0])
    
    if keep_noise:
        noise_indices = np.where(labels == -1)[0]
        selected_indices.extend(noise_indices.tolist())
    
    # Remove duplicates and sort
    selected_indices = np.array(sorted(set(selected_indices)))
    return selected_indices, labels


def downsample_with_hdbscan(particle_type, input_h5, output_json,
                          min_cluster_size, min_samples, keep_noise, use_medoid):
    if particle_type not in ['stars', 'gas', 'dm']:
        raise ValueError(f"particle_type must be 'stars', 'gas', or 'dm', got '{particle_type}'")
    
    print(f"Loading {particle_type} data from {input_h5}...")
    
    with h5py.File(input_h5, 'r') as f:
        if particle_type not in f:
            raise ValueError(f"Particle type '{particle_type}' not found in {input_h5}")
        
        particle_group = f[particle_type]
        pos = particle_group['pos'][:]  # only load positions
        
        print(f"Loaded {len(pos)} {particle_type} particles")
        print(f"Running HDBSCAN with min_cluster_size={min_cluster_size}, min_samples={min_samples}...")
        
        # Run HDBSCAN on positions - get selected indices only
        selected_indices, labels = hdbscan_downsample_indices(
            pos, 
            min_cluster_size=min_cluster_size, 
            min_samples=min_samples,
            keep_noise=keep_noise,
            use_medoid=use_medoid,
        )
        
        X_down_count = len(selected_indices)
        compression_ratio = len(pos) / X_down_count if X_down_count > 0 else float('inf')
        print(f"Downsampled {len(pos)} -> {X_down_count} particles (compression: {compression_ratio:.2f}x)")
        
        # lazy load properties after running hdbscan
        has_mass = 'mass' in particle_group
        has_vel = 'vel' in particle_group
        has_age = 'age' in particle_group
        has_temp = 'temp' in particle_group
        has_metal = 'metal' in particle_group
        
        mass_sel = particle_group['mass'][selected_indices] if has_mass else None
        vel_sel = particle_group['vel'][selected_indices] if has_vel else None
        age_sel = particle_group['age'][selected_indices] if has_age else None
        temp_sel = particle_group['temp'][selected_indices] if has_temp else None
        metal_sel = particle_group['metal'][selected_indices] if has_metal else None
    
    # Create JSON output in the same format as sequential_sample
    particle_data = []
    sample_count = 0
    
    for i, idx in enumerate(selected_indices):
        x, y, z = (float(v) for v in pos[idx])
        
        particle_dict = {
            "position": {"x": x, "y": y, "z": z},
            "size": 0.0,
        }
        
        # Add particle type specific fields - using lazy-loaded selected arrays
        if particle_type == 'stars':
            particle_dict["mass"] = float(mass_sel[i]) if mass_sel is not None else 1.0
            if vel_sel is not None:
                vx, vy, vz = (float(v) for v in vel_sel[i])
                particle_dict["velocity"] = {"x": vx, "y": vy, "z": vz}
            if age_sel is not None:
                particle_dict["age"] = float(age_sel[i])
            # Add color based on mass
            mass = particle_dict["mass"]
            r = min(1.0, 0.5 + 0.5 * (mass / 10.0))
            g = min(1.0, 0.5 + 0.5 * (mass / 10.0))
            b = 0.0
            particle_dict["color"] = {"r": r, "g": g, "b": b, "a": 1.0}
            
        elif particle_type == 'gas':
            particle_dict["mass"] = float(mass_sel[i]) if mass_sel is not None else 1.0
            if temp_sel is not None:
                particle_dict["temperature"] = float(temp_sel[i])
            # Add color based on metallicity
            if metal_sel is not None:
                metallicity = float(metal_sel[i])
                vmin, vmax = 1e-4, 1e-1
                m = max(vmin, min(vmax, metallicity))
                logm = math.log10(m)
                logmin = math.log10(vmin)
                logmax = math.log10(vmax)
                x_norm = (logm - logmin) / (logmax - logmin)
                x_norm = max(0.0, min(1.0, x_norm ** 0.7))
                r = (1 - x_norm) * 0.0 + x_norm * 0.3
                g = (1 - x_norm) * 0.0 + x_norm * 0.7
                b = (1 - x_norm) * 0.3 + x_norm * 1.0
                particle_dict["color"] = {"r": r, "g": g, "b": b, "a": 1.0}
            
        elif particle_type == 'dm':
            particle_dict["mass"] = float(mass_sel[i]) if mass_sel is not None else 1.0
        
        particle_data.append(particle_dict)
        sample_count += 1
    
    print(f"Writing downsampled data to {output_json}...")
    os.makedirs(os.path.dirname(output_json), exist_ok=True)
    
    with open(output_json, "w", encoding="utf-8") as f:
        json.dump({particle_type: particle_data}, f, indent=4)
    
    
    return sample_count


def dbscan_sequential_json(input_json, output_json,
                          min_cluster_size,
                          min_samples,
                          keep_noise):
    """
    ASSUMES JSON is already sequential-sampled.
    Loads → full HDBSCAN → saves new JSON with density structure.
    
    Fast since sequential files are ~10-50x smaller than raw!
    """
    print(f"Loading pre-sampled JSON from {input_json}...")
    
    # Load JSON
    with open(input_json, 'r', encoding='utf-8') as f:
        data = json.load(f)
    
    particle_type = list(data.keys())[0]
    particles = data[particle_type]
    
    print(f"Found {len(particles)} {particle_type} particles (already sequential-sampled)")
    
    # Extract positions
    positions = np.array([
        [p["position"]["x"], p["position"]["y"], p["position"]["z"]] 
        for p in particles
    ], dtype=np.float32)
    
    print(f"Position array: {positions.shape}")
    
    # Full HDBSCAN on already-sampled data (fast!)
    print(f"Running HDBSCAN with min_cluster_size={min_cluster_size}, min_samples={min_samples}...")
    clusterer = hdbscan.HDBSCAN(
        min_cluster_size=min_cluster_size,
        min_samples=min_samples,
        cluster_selection_method='eom'
    )
    labels = clusterer.fit_predict(positions)
    
    print(f"HDBSCAN complete: {len(np.unique(labels))} total labels")
    
    # Select medoids from clusters + noise
    unique_labels = np.unique(labels[labels >= 0])
    selected_indices = []
    
    for lab in unique_labels:
        mask = labels == lab
        cluster_pts = positions[mask]
        centroid = cluster_pts.mean(axis=0)
        medoid_idx = np.argmin(np.sum((cluster_pts - centroid)**2, axis=1))
        selected_indices.append(np.where(mask)[0][medoid_idx])
    
    if keep_noise:
        noise_idx = np.where(labels == -1)[0]
        selected_indices.extend(noise_idx)
    
    selected_indices = np.sort(selected_indices)
    
    # Preserve original particle attributes
    output_particles = [particles[i] for i in selected_indices]
    
    n_input, n_output = len(particles), len(output_particles)
    compression = n_input / n_output if n_output > 0 else float('inf')
    
    print(f"Downsampled {n_input:,} -> {n_output:,} particles ({compression:.2f}x)")
    
    # Save
    print(f"Saving to {output_json}...")
    os.makedirs(os.path.dirname(output_json), exist_ok=True)
    
    with open(output_json, "w", encoding="utf-8") as f:
        json.dump({particle_type: output_particles}, f, indent=4)
    
    print(f"✓ Complete! {output_json}")
    return n_output

if __name__ == '__main__':
    # Example usage: downsample stars, gas, and dark matter particles
    # input_file = "./galaxy-sim-vis/GalaxyData/converted_data/galaxy_00186_full_plus.h5"
    output_dir = "./galaxy-sim-vis/Assets/StreamingAssets"
    
    dbscan_sequential_json(
		input_json=f"{output_dir}/stars.data.json",
		output_json=f"{output_dir}/stars_dbscan.data.json",
		min_cluster_size=10,
		min_samples=5,
		keep_noise=True
	)
