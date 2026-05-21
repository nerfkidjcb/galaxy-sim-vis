You should be able to drop this repository in a blank Unity project making sure `./galaxy-sim-vis` is at the root of the project. This project does not include all Unity files, only those that are modified from a blank project.

All preprocessing code lives in `./preprocessing`, you will need to create a python environment and install the following packages:
- pynbody
- e3nn
- matplotlib
- numpy
- h5py
- tqdm
- torch

The raw data must be uploaded to `./galaxy-sim-vis/GalaxyData` (see `./preprocssing/convert_from_pynbody.py` for details on how it is loaded)

Running `./preprocessing/pipeline.py` will trigger the preprocessing and upload output JSON into `./galaxy-sim-vis/Assets/StreamingAssets` which is where Unity expects runtime file resources to be.