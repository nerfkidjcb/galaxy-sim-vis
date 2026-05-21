# take all particles within radius of center, and voxel if needed, keep under 1gb

import h5py
import json
import gzip
import argparse
import numpy as np
from collections import defaultdict
from tqdm import tqdm


def voxel_key(pos, voxel_size):
	return tuple((pos // voxel_size).astype(int))


def gas_colour_map(metallicity):
	r = min(1.0, metallicity)
	g = min(1.0, 1.0 - abs(metallicity - 0.5) * 2)
	b = min(1.0, 1.0 - metallicity)
	return (r, g, b, 1.0)


def stream_gas_within_radius(h5_file, out_path, center, radius,
							 voxel_size=1.0, gas_max_per_voxel=3,
							 gas_sample_frac=1.0, precision=3,
							 compress=False, chunk_size=50000):
	center = np.array(center, dtype=float)
	radius_sq = float(radius) ** 2

	first = True
	voxel_counts = defaultdict(int)

	with h5py.File(h5_file, 'r') as f:
		gas_pos = f['gas']['pos']
		gas_mass = f['gas']['mass']
		gas_metal = f['gas']['metal']
		n_gas = gas_pos.shape[0]

		opener = gzip.open if compress else open
		mode = 'wt' if compress else 'w'
		with opener(out_path, mode, encoding='utf-8') as out_f:
			out_f.write('{"gas":[')

			for start in tqdm(range(0, n_gas, chunk_size), desc='chunks'):
				end = min(start + chunk_size, n_gas)
				# iterate entries in chunk
				for i in range(start, end):
					pos = gas_pos[i]
					# quick radius test
					if np.sum((pos - center) ** 2) > radius_sq:
						continue

					key = voxel_key(pos, voxel_size)
					if voxel_counts[key] >= gas_max_per_voxel:
						continue

					if gas_sample_frac < 1.0 and np.random.rand() > gas_sample_frac:
						continue

					mass = gas_mass[i]
					metal = gas_metal[i]

					voxel_counts[key] += 1

					col = gas_colour_map(metal)
					x, y, z = [round(float(v), precision) for v in pos]
					m = round(float(mass), precision)
					r, g, b, a = [round(float(v), precision) for v in col]

					# format entry as object with headers like stars.py: position, mass, color
					entry_obj = {
						"position": {"x": x, "y": y, "z": z},
						"mass": m,
						"color": {"r": r, "g": g, "b": b, "a": a}
					}
					entry = json.dumps(entry_obj, separators=(',', ':'), ensure_ascii=False)
					if not first:
						out_f.write(',')
					out_f.write(entry)
					first = False

			out_f.write(']}')

	return out_path


def estimate_radius_for_target(h5_file, center, target_bytes,
							   precision=3, sample_frac=1.0,
							   probe_samples=10000, random_seed=0,
							   voxel_size=1.0, gas_max_per_voxel=3):
	"""
	Estimate radius (from center) that will include approximately enough particles
	so that, after sampling fraction, the raw JSON size will be near target_bytes.

	Method: randomly sample up to probe_samples particle indices, compute
	their distances to center, build JSON strings for those sample entries to
	estimate average bytes per entry, then pick the distance quantile matching
	required_fraction = required_entries / total_count.

	This version simulates the per-voxel cap using the sample and binary-searches
	a radius that yields the required kept count.

	Notes: This is an estimate. Results vary with randomness and probe size.
	"""
	rng = np.random.default_rng(random_seed)
	with h5py.File(h5_file, 'r') as f:
		gas_pos = f['gas']['pos']
		gas_mass = f['gas']['mass']
		gas_metal = f['gas']['metal']
		n_gas = gas_pos.shape[0]

		# pick sample indices
		k = min(probe_samples, n_gas)
		indices = rng.choice(n_gas, k, replace=False)

		dists = []
		sample_voxels = []
		positions = []
		# stream-average the JSON byte size to avoid storing all sample objects in memory
		total_sample_bytes = 0
		for idx in indices:
			pos = gas_pos[idx]
			mass = gas_mass[idx]
			metal = gas_metal[idx]
			# build sample entry with the same formatting used for output
			x, y, z = [round(float(v), precision) for v in pos]
			m = round(float(mass), precision)
			r, g, b, a = [round(float(v), precision) for v in gas_colour_map(metal)]
			entry_obj = {
				"position": {"x": x, "y": y, "z": z},
				"mass": m,
				"color": {"r": r, "g": g, "b": b, "a": a},
				"size": 0.0  # placeholder size
			}
			# compute bytes for this sample (compact separators)
			s = json.dumps(entry_obj, separators=(',', ':'), ensure_ascii=False)
			total_sample_bytes += len(s.encode('utf-8'))
			dist = np.linalg.norm(pos - np.array(center, dtype=float))
			dists.append(dist)
			positions.append(pos)
			sample_voxels.append(voxel_key(pos, voxel_size))

	# estimate avg bytes per entry using the streamed byte total computed above
	if k > 0:
		avg_entry_bytes = total_sample_bytes / k
	else:
		avg_entry_bytes = 0

	required_entries = target_bytes / avg_entry_bytes
	# account for sampling fraction: if we'll sample later, need more particles in radius
	if sample_frac > 0:
		required_entries = required_entries / sample_frac

	# clamp
	if required_entries >= n_gas:
		return float('inf'), avg_entry_bytes, n_gas

	# Use probe samples to estimate effect of voxel capping. We'll binary-search a radius
	# over sampled distances to find the one that yields enough kept particles.
	dists = np.array(dists)
	positions = np.array(positions)
	# keep sample_voxels as a list of tuples (hashable)
	k = len(dists)

	# helper: given radius r, compute estimated total kept particles after per-voxel cap
	def estimated_kept_for_radius(r):
		mask = dists <= r
		if not np.any(mask):
			return 0.0
		# count per-voxel in the sample within radius
		idxs = np.nonzero(mask)[0]
		voxels_in = [sample_voxels[i] for i in idxs]
		counts = {}
		for v in voxels_in:
			counts[v] = counts.get(v, 0) + 1
		kept_in_sample = sum(min(c, gas_max_per_voxel) for c in counts.values())
		# scale up to total dataset
		est_total_kept = (kept_in_sample / k) * n_gas
		return est_total_kept

	# binary search radius between 0 and max(dists)
	lo = 0.0
	hi = float(dists.max())
	for _ in range(40):
		mid = (lo + hi) / 2.0
		if estimated_kept_for_radius(mid) >= required_entries:
			hi = mid
		else:
			lo = mid

	radius_est = hi
	return radius_est, avg_entry_bytes, n_gas


def parse_args():
	p = argparse.ArgumentParser(description='Stream gas particles within radius to compact JSON')
	p.add_argument('--h5', default='./galaxy-sim-vis/GalaxyData/converted_data/galaxy_00186_full.h5')
	p.add_argument('--out', default='./galaxy-sim-vis/Assets/StreamingAssets/gas_radii.data.json')
	p.add_argument('--center', nargs=3, type=float, default=[0.0, 0.0, 0.0])
	p.add_argument('--radius', type=float, required=False,
				   help='Radius to include (if not set, --target-mb must be used)')
	p.add_argument('--voxel-size', type=float, default=1.0)
	p.add_argument('--max-per-voxel', type=int, default=3)
	p.add_argument('--sample-frac', type=float, default=1.0)
	p.add_argument('--precision', type=int, default=3)
	p.add_argument('--compress', action='store_true')
	p.add_argument('--target-mb', type=float, default=None,
				   help='If set, estimate a radius that will produce ~target MB raw JSON')
	p.add_argument('--probe-samples', type=int, default=10000,
				   help='Number of particles to sample when estimating radius')
	return p.parse_args()


if __name__ == '__main__':
	args = parse_args()
	# require either radius or target-mb
	if args.radius is None and args.target_mb is None:
		raise SystemExit('error: must provide --radius or --target-mb')

	# if target-mb specified, estimate radius first
	if args.target_mb is not None:
		target_bytes = args.target_mb * 1024 * 1024
		est_radius, avg_bytes, n_total = estimate_radius_for_target(
			args.h5, args.center, target_bytes,
			precision=args.precision, sample_frac=args.sample_frac,
			probe_samples=args.probe_samples,
			voxel_size=args.voxel_size, gas_max_per_voxel=args.max_per_voxel
		)
		if np.isinf(est_radius):
			print('Target size requires keeping all particles; estimated radius=inf')
		else:
			print(f'Estimated radius to hit ~{args.target_mb} MB: {est_radius:.3f} (avg bytes/entry {avg_bytes:.1f}, total particles {n_total})')
			args.radius = est_radius
	out = stream_gas_within_radius(
		args.h5, args.out, args.center, args.radius,
		voxel_size=args.voxel_size,
		gas_max_per_voxel=args.max_per_voxel,
		gas_sample_frac=args.sample_frac,
		precision=args.precision,
		compress=args.compress
	)
	print(f'Wrote gas (within radius) to {out}')
