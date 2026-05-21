import os
import numpy as np
import matplotlib.pyplot as plt


def plot_sph_opacity_histogram(data_dir, particle_types=("gas", "stars", "dm")):
    """
    Load SPH opacity CSVs and plot a combined histogram across all particle types.
    
    Args:
        data_dir: Directory containing the *_new_opacity.csv files
        particle_types: Tuple of particle type names to load
    """
    opacities_by_type = {}
    all_opacities = np.array([], dtype=np.float32)
    
    # Load opacity data for each particle type
    for ptype in particle_types:
        csv_path = os.path.join(data_dir, f"{ptype}_new_opacity.csv")
        if os.path.exists(csv_path):
            opacities = np.genfromtxt(csv_path, delimiter=",", dtype=np.float32)
            if opacities.ndim == 0:
                # Single value case
                opacities = np.array([opacities], dtype=np.float32)
            opacities_by_type[ptype] = opacities
            all_opacities = np.concatenate([all_opacities, opacities])
            print(f"Loaded {ptype}: {len(opacities)} particles "
                  f"(min={opacities.min():.4f}, max={opacities.max():.4f}, "
                  f"mean={opacities.mean():.4f})")
        else:
            print(f"Warning: {csv_path} not found, skipping {ptype}")
    
    if len(all_opacities) == 0:
        print("Error: No opacity data could be loaded!")
        return
    
    # Create stacked histogram plot
    fig, ax = plt.subplots(figsize=(12, 6))
    
    # Colors for each particle type
    colors = {"gas": "blue", "stars": "yellow", "dm": "red"}
    
    # Prepare data for stacked histogram
    data_to_plot = []
    labels_to_plot = []
    colors_to_plot = []
    
    for ptype in particle_types:
        if ptype in opacities_by_type:
            data_to_plot.append(opacities_by_type[ptype])
            labels_to_plot.append(f"{ptype} (n={len(opacities_by_type[ptype])})")
            colors_to_plot.append(colors.get(ptype, "gray"))
    
    # Plot stacked histogram
    ax.hist(data_to_plot, bins=50, stacked=True, label=labels_to_plot, color=colors_to_plot)
    
    ax.set_xlabel("Opacity", fontsize=12)
    ax.set_ylabel("Frequency", fontsize=12)
    ax.set_title("SPH Opacity Distribution Across All Particle Types", fontsize=14)
    ax.legend()
    ax.grid(True, alpha=0.3)
    
    # Save and display
    output_path = os.path.join(data_dir, "opacity_histogram.png")
    plt.savefig(output_path, dpi=150, bbox_inches="tight")
    print(f"\nSaved histogram to {output_path}")
    
    # Print summary statistics
    print("\nOverall opacity statistics:")
    print(f"  Total particles: {len(all_opacities)}")
    print(f"  Min: {all_opacities.min():.4f}")
    print(f"  Max: {all_opacities.max():.4f}")
    print(f"  Mean: {all_opacities.mean():.4f}")
    print(f"  Median: {np.median(all_opacities):.4f}")
    print(f"  Std: {all_opacities.std():.4f}")
    
    plt.show()


if __name__ == "__main__":
    import sys
    
    data_dir = sys.argv[1] if len(sys.argv) > 1 else "./galaxy-sim-vis/GalaxyData/converted_data"
    plot_sph_opacity_histogram(data_dir)
