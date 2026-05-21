# assuming already converted data

# if sph, do sph
from sph_opacity import add_sph_opacity

# if select feature, do that
from star.wavelet.wavelet_selector import extract_wavelet_spin_tails

# run star output, run dm output, run gas output
from star.sequential_sample import sequential_sample as star_sequential_sample
from dm.sequential_sample import sequential_sample as dm_sequential_sample
from gas.sequential_sample import sequential_sample as gas_sequential_sample

USE_SPH_OPACITY = True

WAVELET_FEATURES = False

RAW_CONVERTED_H5 = (
    "./galaxy-sim-vis/GalaxyData/converted_data/galaxy_00186_full_plus.h5"
)
SPH_OPACITY_H5 = (
    "./galaxy-sim-vis/GalaxyData/converted_data/galaxy_00186_full_plus_opacity.h5"
)
WAVELET_FEATURES_H5 = (
    "./galaxy-sim-vis/GalaxyData/converted_data/galaxy_00186_full_plus_wavelet.h5"
)
WAVELET_OUTPUT_JSON = (
    "./galaxy-sim-vis/Assets/StreamingAssets/stars_wavelet_selected.data.json"
)
WAVELET_RADIAL_SHELLS = 3 # 2 or 3 really
WAVELET_PERCENTILE = 60.0
WAVELET_L_MAX = 3 
WAVELET_DEVICE = "cuda"
WAVELET_MAX_INPUT_STARS = 50000 # todo mess with this to see what changes
WAVELET_RANDOM_SEED = 42


STAR_OUTPUT_JSON = "./galaxy-sim-vis/Assets/StreamingAssets/stars_pipeline.data.json"
DM_OUTPUT_JSON = "./galaxy-sim-vis/Assets/StreamingAssets/dm_pipeline.data.json"
GAS_OUTPUT_JSON = "./galaxy-sim-vis/Assets/StreamingAssets/gas_pipeline.data.json"

STAR_SAMPLE_N = 100
DM_SAMPLE_N = 240
GAS_SAMPLE_N = 500


def main():
    input_h5 = RAW_CONVERTED_H5 # if we run sph or wavelets, we will sample from different h5 files they output

    if USE_SPH_OPACITY:
        print("Adding SPH opacity fields...")
        add_sph_opacity(RAW_CONVERTED_H5, SPH_OPACITY_H5)
        input_h5 = SPH_OPACITY_H5

    if WAVELET_FEATURES:
        print("Adding harmonic spin features...")
        extract_wavelet_spin_tails(
            input_h5,
            WAVELET_OUTPUT_JSON,
            WAVELET_RADIAL_SHELLS,
            WAVELET_PERCENTILE,
            WAVELET_L_MAX,
            WAVELET_DEVICE,
            WAVELET_MAX_INPUT_STARS,
            WAVELET_RANDOM_SEED,
        )

    print("Running star sequential sampling...")
    star_sequential_sample(input_h5, STAR_OUTPUT_JSON, STAR_SAMPLE_N)

    print("Running gas sequential sampling...")
    gas_sequential_sample(input_h5, GAS_OUTPUT_JSON, GAS_SAMPLE_N)

    print("Running DM sequential sampling...")
    dm_sequential_sample(input_h5, DM_OUTPUT_JSON, DM_SAMPLE_N)
    


if __name__ == "__main__":
    main()
