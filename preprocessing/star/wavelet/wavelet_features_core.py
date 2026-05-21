import math
import os
import numpy as np
import torch
from e3nn import o3


def gaussian_density_from_points(
    pos,
    masses,
    grid_size,
    sigma,
    box_margin,
    device,
):
    """
    Embed static point particles into a 3D Gaussian density field rho(x).
    Returns rho as torch tensor (1, 1, M, N, O) and metadata.
    """
    if pos.ndim != 2 or pos.shape[1] != 3:
        raise ValueError("pos must have shape (N, 3)")

    N = pos.shape[0]
    if N == 0:
        raise ValueError("pos is empty")

    if masses is None:
        masses = np.ones(N, dtype=np.float32)
    else:
        masses = np.asarray(masses, dtype=np.float32)
        if masses.shape != (N,):
            raise ValueError("masses must have shape (N,)")

    if device == "auto":
        device = "cuda" if torch.cuda.is_available() else "cpu"

    center = np.median(pos, axis=0)
    rel = pos - center

    radii = np.linalg.norm(rel, axis=1)
    r_max = float(np.max(radii))
    box_half = r_max * box_margin if r_max > 0 else 1.0

    M = N_grid = O_grid = int(grid_size)
    xs = np.linspace(-box_half, box_half, M, dtype=np.float32)
    ys = np.linspace(-box_half, box_half, N_grid, dtype=np.float32)
    zs = np.linspace(-box_half, box_half, O_grid, dtype=np.float32)

    if sigma is None:
        volume = (2.0 * box_half) ** 3
        mean_spacing = (volume / max(N, 1)) ** (1.0 / 3.0)
        sigma = 0.5 * mean_spacing

    sigma = float(sigma)
    sigma2 = sigma * sigma

    rho = torch.zeros((M, N_grid, O_grid), dtype=torch.float32, device=device)

    X, Y, Z = torch.meshgrid(
        torch.from_numpy(xs).to(device),
        torch.from_numpy(ys).to(device),
        torch.from_numpy(zs).to(device),
        indexing="ij",
    )

    max_offset = int(math.ceil(3.0 * sigma * M / (2.0 * box_half)))

    for p, w in zip(rel, masses):
        px, py, pz = [float(v) for v in p]

        ix = int((px + box_half) / (2.0 * box_half) * (M - 1))
        iy = int((py + box_half) / (2.0 * box_half) * (N_grid - 1))
        iz = int((pz + box_half) / (2.0 * box_half) * (O_grid - 1))

        ix_min = max(ix - max_offset, 0)
        ix_max = min(ix + max_offset + 1, M)
        iy_min = max(iy - max_offset, 0)
        iy_max = min(iy + max_offset + 1, N_grid)
        iz_min = max(iz - max_offset, 0)
        iz_max = min(iz + max_offset + 1, O_grid)

        X_loc = X[ix_min:ix_max, iy_min:iy_max, iz_min:iz_max]
        Y_loc = Y[ix_min:ix_max, iy_min:iy_max, iz_min:iz_max]
        Z_loc = Z[ix_min:ix_max, iy_min:iy_max, iz_min:iz_max]

        dx2 = (X_loc - px) ** 2
        dy2 = (Y_loc - py) ** 2
        dz2 = (Z_loc - pz) ** 2
        dist2 = dx2 + dy2 + dz2

        contrib = float(w) * torch.exp(-0.5 * dist2 / sigma2)
        rho[ix_min:ix_max, iy_min:iy_max, iz_min:iz_max] += contrib

    rho = rho[None, None, ...]  # (B=1, C=1, M, N, O)

    meta = {
        "center": center.astype(np.float32),
        "box_half": float(box_half),
        "grid_size": int(grid_size),
        "xs": xs,
        "ys": ys,
        "zs": zs,
        "sigma": float(sigma),
        "device": device,
    }
    return rho, meta


def compute_solid_harmonics_wavelets(
    pos,
    density,
    metadata,
    l_max,
    n_radial,
    patch_radius,
):
    """
    Compute per-star wavelet features using e3nn solid harmonics wavelets.
    
    For each star, extracts local density patch and compute solid harmonic
    expansion coefficients as wavelet descriptors.
    """
    device = density.device
    N = pos.shape[0]
    M, N_grid, O_grid = density.shape[2:5]
    
    center = metadata["center"]
    box_half = metadata["box_half"]
    xs = metadata["xs"]
    ys = metadata["ys"]
    zs = metadata["zs"]
    
    # Relative positions
    rel_pos = pos - center  # (N, 3)
    
    # Convert to grid indices and clip within grid bounds
    grid_indices = np.zeros((N, 3), dtype=np.int32)
    grid_indices[:, 0] = np.clip(
        ((rel_pos[:, 0] + box_half) / (2.0 * box_half) * (M - 1)).astype(int),
        0, M - 1
    )
    grid_indices[:, 1] = np.clip(
        ((rel_pos[:, 1] + box_half) / (2.0 * box_half) * (N_grid - 1)).astype(int),
        0, N_grid - 1
    )
    grid_indices[:, 2] = np.clip(
        ((rel_pos[:, 2] + box_half) / (2.0 * box_half) * (O_grid - 1)).astype(int),
        0, O_grid - 1
    )
    
    # Setup spherical harmonics basis
    irreps_sh = o3.Irreps.spherical_harmonics(lmax=l_max)
    
    # Interpret small patch_radius as fraction of box_half for scale invariance
    patch_radius_world = (
        float(patch_radius) * float(box_half)
        if float(patch_radius) <= 1.0
        else float(patch_radius)
    )

    # Radial basis centers
    r_centers = torch.linspace(0.0, patch_radius_world, n_radial, device=device)
    radial_width = max(patch_radius_world / max(n_radial - 1, 1), 1e-3)
    gamma = 1.0 / (radial_width**2 + 1e-8)

    # Extract patch radius in grid units and enforce a minimum local support.
    patch_grid = int(np.ceil(patch_radius_world * (M - 1) / (2.0 * box_half)))
    patch_grid = max(2, patch_grid)
    
    features = np.zeros(N, dtype=np.float32)
    
    for star_idx in range(N):
        if star_idx > 0 and star_idx % 500 == 0:
            print(f"  wavelet progress: {star_idx}/{N}")

        ix, iy, iz = grid_indices[star_idx]
        
        # Define patch bounds
        ix_min = max(ix - patch_grid, 0)
        ix_max = min(ix + patch_grid + 1, M)
        iy_min = max(iy - patch_grid, 0)
        iy_max = min(iy + patch_grid + 1, N_grid)
        iz_min = max(iz - patch_grid, 0)
        iz_max = min(iz + patch_grid + 1, O_grid)
        
        # Extract local density patch
        patch = density[0, 0, ix_min:ix_max, iy_min:iy_max, iz_min:iz_max]
        
        if patch.numel() < 2:
            # This patch doesnt have enough points in it
            features[star_idx] = 0.0
            continue
        
        # Get grid coordinates for patch
        xs_patch = xs[ix_min:ix_max]
        ys_patch = ys[iy_min:iy_max]
        zs_patch = zs[iz_min:iz_max]
        
        X, Y, Z = torch.meshgrid(
            torch.from_numpy(xs_patch).to(device),
            torch.from_numpy(ys_patch).to(device),
            torch.from_numpy(zs_patch).to(device),
            indexing="ij",
        )
        
        # Relative coordinates w.r.t. star position
        star_pos_world = rel_pos[star_idx]  # (3,)
        dX = X - star_pos_world[0]
        dY = Y - star_pos_world[1]
        dZ = Z - star_pos_world[2]
        
        # Radial distance and direction
        r = torch.sqrt(dX**2 + dY**2 + dZ**2 + 1e-8)
        dirs = torch.stack([dX, dY, dZ], dim=-1) / r.unsqueeze(-1)
        
        # Flatten for spherical harmonic evaluation
        dirs_flat = dirs.reshape(-1, 3)
        r_flat = r.reshape(-1)
        rho_flat = patch.reshape(-1)
        
        # Compute spherical harmonics
        Y_lm = o3.spherical_harmonics(
            irreps_sh,
            dirs_flat,
            normalize=True,
            normalization="component",
        )  # (n_points, dim_sh)
        
        # Compute radial basis
        radial = torch.exp(-gamma * (r_flat.unsqueeze(1) - r_centers.unsqueeze(0)) ** 2)
        
        # Compute wavelet coefficients: weighted sum of density * harmonic * radial
        weighted_rho = rho_flat.unsqueeze(1) * radial  # (n_points, n_radial)
        
        # Sum over spatial points
        coeffs_list = []
        start_idx = 0
        for l in range(l_max + 1):
            num_m = 2 * l + 1
            Y_lm_l = Y_lm[:, start_idx:start_idx + num_m]  # (n_points, 2l+1)
            
            # Coefficient for each radial band
            c_l = []
            for n_idx in range(n_radial):
                w = weighted_rho[:, n_idx:n_idx + 1]  # (n_points, 1)
                c = (w * Y_lm_l).sum(dim=0)  # (2l+1,)
                c_l.append(c)
            c_l = torch.stack(c_l, dim=0)  # (n_radial, 2l+1)
            
            # Magnitude of coefficients (invariant across rotations)
            mag_l = (c_l.abs() ** 2).sum(dim=1).sqrt()  # (n_radial,)
            coeffs_list.append(mag_l)
            
            start_idx += num_m
        
        # Combine: L2 norm of all wavelet magnitudes
        all_coeffs = torch.cat(coeffs_list, dim=0)
        feature_value = float(torch.linalg.norm(all_coeffs))
        features[star_idx] = feature_value
    
    return features


def visualise_solid_harmonics_basis(
    l_max,
    n_radial,
    patch_radius,
    output_dir,
    include_3d=True,
):
    """Save quick diagnostic plots of the solid-harmonic wavelet basis. - Vibe coded claude
    """
    import matplotlib.pyplot as plt
    from matplotlib import cm as mpl_cm
    from matplotlib import colors as mpl_colors

    os.makedirs(output_dir, exist_ok=True)

    # Radial basis (normalized radius in [0, patch_radius]).
    patch_radius = float(max(patch_radius, 1e-6))
    r = np.linspace(0.0, patch_radius, 400, dtype=np.float32)
    r_centers = np.linspace(0.0, patch_radius, int(n_radial), dtype=np.float32)
    radial_width = max(patch_radius / max(int(n_radial) - 1, 1), 1e-3)
    gamma = 1.0 / (radial_width**2 + 1e-8)

    plt.figure(figsize=(7, 4))
    for idx, rc in enumerate(r_centers):
        radial = np.exp(-gamma * (r - rc) ** 2)
        plt.plot(r, radial, label=f"n={idx}")
    plt.title("Radial Gaussian Basis")
    plt.xlabel("r")
    plt.ylabel("R_n(r)")
    plt.legend(loc="best")
    plt.tight_layout()
    plt.savefig(os.path.join(output_dir, "radial_basis.png"), dpi=160)
    plt.close()

    # Angular basis sampled on the sphere grid.
    n_theta, n_phi = 120, 240
    theta = np.linspace(1e-4, np.pi - 1e-4, n_theta, dtype=np.float32)
    phi = np.linspace(0.0, 2.0 * np.pi, n_phi, endpoint=False, dtype=np.float32)
    T, P = np.meshgrid(theta, phi, indexing="ij")

    x = np.sin(T) * np.cos(P)
    y = np.sin(T) * np.sin(P)
    z = np.cos(T)
    dirs = np.stack([x, y, z], axis=-1).reshape(-1, 3)

    dirs_t = torch.from_numpy(dirs).to(dtype=torch.float32)
    irreps_sh = o3.Irreps.spherical_harmonics(lmax=int(l_max))
    Y = o3.spherical_harmonics(
        irreps_sh,
        dirs_t,
        normalize=True,
        normalization="component",
    ).cpu().numpy()

    start_idx = 0
    for l in range(int(l_max) + 1):
        num_m = 2 * l + 1
        Y_l = Y[:, start_idx:start_idx + num_m].reshape(n_theta, n_phi, num_m)

        fig, axes = plt.subplots(1, num_m, figsize=(max(4, 2.3 * num_m), 2.8))
        if num_m == 1:
            axes = [axes]

        vmax = float(np.max(np.abs(Y_l)))
        vmax = max(vmax, 1e-8)
        for j, ax in enumerate(axes):
            m = j - l
            im = ax.imshow(
                Y_l[:, :, j],
                cmap="coolwarm",
                origin="lower",
                aspect="auto",
                vmin=-vmax,
                vmax=vmax,
                extent=[0.0, 2.0 * np.pi, 0.0, np.pi],
            )
            ax.set_title(f"l={l}, m={m}", fontsize=9)
            ax.set_xticks([0.0, np.pi, 2.0 * np.pi])
            ax.set_xticklabels(["0", "π", "2π"], fontsize=8)
            ax.set_yticks([0.0, np.pi / 2.0, np.pi])
            ax.set_yticklabels(["0", "π/2", "π"], fontsize=8)

        fig.colorbar(im, ax=axes, shrink=0.8)
        fig.suptitle(f"Spherical Harmonics Components (l={l})", fontsize=11)
        fig.tight_layout()
        fig.savefig(
            os.path.join(output_dir, f"spherical_harmonics_l{l}.png"),
            dpi=160,
        )
        plt.close(fig)

        if include_3d:
            fig_3d = plt.figure(figsize=(max(4, 2.7 * num_m), 3.4))
            axes_3d = [
                fig_3d.add_subplot(1, num_m, idx + 1, projection="3d")
                for idx in range(num_m)
            ]

            norm = mpl_colors.Normalize(vmin=-vmax, vmax=vmax)
            cmap = mpl_cm.get_cmap("coolwarm")

            for j, ax3d in enumerate(axes_3d):
                m = j - l
                values = Y_l[:, :, j]

                # Small radial deformation makes nodal structure easier to see.
                radius = 1.0 + 0.35 * (values / vmax)
                X3 = radius * x
                Y3 = radius * y
                Z3 = radius * z

                face_colours = cmap(norm(values))
                ax3d.plot_surface(
                    X3,
                    Y3,
                    Z3,
                    facecolors=face_colours,
                    linewidth=0,
                    antialiased=False,
                    shade=False,
                    rstride=2,
                    cstride=2,
                )
                ax3d.set_title(f"l={l}, m={m}", fontsize=9)
                ax3d.set_axis_off()
                ax3d.set_box_aspect((1.0, 1.0, 1.0))
                ax3d.view_init(elev=22, azim=35)

            sm = mpl_cm.ScalarMappable(norm=norm, cmap=cmap)
            sm.set_array([])
            fig_3d.colorbar(sm, ax=axes_3d, shrink=0.75, pad=0.02)
            fig_3d.suptitle(f"3D Spherical Harmonics Surfaces (l={l})", fontsize=11)
            fig_3d.tight_layout()
            fig_3d.savefig(
                os.path.join(output_dir, f"spherical_harmonics_3d_l{l}.png"),
                dpi=160,
            )
            plt.close(fig_3d)

        start_idx += num_m


def compute_e3nn_wavelet_features_and_select(
    pos,
    masses,
    grid_size,
    kernel_sigma,
    l_max,
    n_radial,
    patch_radius,
    device,
    percentile,
    debug_visualise_basis=True,
    debug_visualise_dir="wavelet_basis_vis",
):
    """
    Compute e3nn solid harmonic wavelet features and select high-feature value points
    """

    rho, meta = gaussian_density_from_points(
        pos=pos,
        masses=masses,
        grid_size=grid_size,
        sigma=kernel_sigma,
        box_margin=1.1,
        device=device,
    )

    if debug_visualise_basis:
        visualise_solid_harmonics_basis(
            l_max=l_max,
            n_radial=n_radial,
            patch_radius=patch_radius,
            output_dir=debug_visualise_dir,
        )
        print(f"Saved solid harmonic basis visualisations to {debug_visualise_dir}")


    features = compute_solid_harmonics_wavelets(
        pos=pos,
        density=rho,
        metadata=meta,
        l_max=l_max,
        n_radial=n_radial,
        patch_radius=patch_radius,
    )


    threshold = float(np.percentile(features, percentile))
    selected = features >= threshold
    
    return selected, features
