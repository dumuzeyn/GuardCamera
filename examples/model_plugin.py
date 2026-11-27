"""Load your ONNX/PyTorch/other model here once, outside process_frame.

Vision Desk does not install or execute this module. The example recognition
client loads it only when its path is explicitly passed with --plugin.
"""


def process_frame(frame):
    # frame is a full-size BGR ndarray. Perform the preprocessing required by
    # your model here, then run inference and return a JSON-compatible result.
    # This sample only reports dimensions; it performs no object recognition.
    return {"width": frame.shape[1], "height": frame.shape[0]}
