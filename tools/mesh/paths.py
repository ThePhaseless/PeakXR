"""Where the mesh tools read and write: the repo they live in, and a scratch folder for extracted data
(PEAKXR_MESH_DATA, default peakxr-mesh in the system temp folder). Extracted data never goes into the repo."""
import os
import tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", ".."))
DATA = os.environ.get("PEAKXR_MESH_DATA", os.path.join(tempfile.gettempdir(), "peakxr-mesh"))
ITEMS = os.path.join(DATA, "items")
