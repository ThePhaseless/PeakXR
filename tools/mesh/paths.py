"""Where the mesh tools read and write: the repo they live in, and a scratch folder for extracted data
(PEAKXR_MESH_DATA, default /tmp/peakxr-mesh). Extracted data never goes into the repo."""
import os

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", ".."))
DATA = os.environ.get("PEAKXR_MESH_DATA", "/tmp/peakxr-mesh")
ITEMS = os.path.join(DATA, "items")
