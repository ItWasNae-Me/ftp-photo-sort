"""FTP Photo Sort - optional analysis helper.

Called by the Windows app to improve "best shot" suggestions. It uses OpenCV to:
  * measure sharpness at higher resolution than the app does on its own,
  * find faces and check whether eyes are open,
  * measure sharpness inside each face (a soft face is a reject even if the background is sharp).

Protocol
  python ftp_analyse.py --check   -> prints a one-line status, exit code 0 if usable
  python ftp_analyse.py --batch   -> reads image paths from stdin (one per line) and
                                     writes one JSON object per line to stdout:
      {"path": ..., "sharpness": float, "faces": int,
       "faces_open_eyes": int, "face_sharpness": float | null}
      or {"path": ..., "error": "..."}
"""
from __future__ import annotations

import json
import os
import sys
from concurrent.futures import ThreadPoolExecutor

ANALYSIS_LONG_SIDE = 1600


def _load_cv():
    import cv2  # noqa: WPS433 - optional dependency
    import numpy as np

    return cv2, np


def check() -> int:
    try:
        cv2, np = _load_cv()
    except ImportError as exc:  # pragma: no cover - depends on the machine
        print(f"OpenCV is not installed ({exc}). Run: pip install -r requirements.txt", file=sys.stderr)
        return 1
    faces = "face/eye checks on" if hasattr(cv2, "CascadeClassifier") else "face/eye checks need OpenCV 4.x"
    print(f"Python {sys.version.split()[0]}, OpenCV {cv2.__version__}, {faces}")
    return 0


class Analyser:
    def __init__(self):
        cv2, np = _load_cv()
        self.cv2, self.np = cv2, np
        # OpenCV 5 removed the Haar cascades; without them we still report sharpness.
        self.has_faces = hasattr(cv2, "CascadeClassifier") and hasattr(cv2, "data")
        if self.has_faces:
            base = cv2.data.haarcascades
            self.face_xml = os.path.join(base, "haarcascade_frontalface_default.xml")
            self.eye_xml = os.path.join(base, "haarcascade_eye_tree_eyeglasses.xml")

    def _read(self, path: str):
        cv2, np = self.cv2, self.np
        # np.fromfile + imdecode copes with non-ASCII Windows paths, which cv2.imread does not.
        data = np.fromfile(path, dtype=np.uint8)
        img = cv2.imdecode(data, cv2.IMREAD_GRAYSCALE)
        if img is None:
            raise ValueError("unsupported or unreadable image")
        h, w = img.shape[:2]
        scale = ANALYSIS_LONG_SIDE / max(h, w)
        if scale < 1:
            img = cv2.resize(img, (int(w * scale), int(h * scale)), interpolation=cv2.INTER_AREA)
        return img

    def analyse(self, path: str) -> dict:
        cv2 = self.cv2
        gray = self._read(path)
        sharpness = float(cv2.Laplacian(gray, cv2.CV_64F).var())
        if not self.has_faces:
            return {"path": path, "sharpness": sharpness, "faces": 0, "faces_open_eyes": 0, "face_sharpness": None}

        # Cascade classifiers are not thread-safe, so each call gets its own.
        face_cascade = cv2.CascadeClassifier(self.face_xml)
        eye_cascade = cv2.CascadeClassifier(self.eye_xml)

        min_face = max(40, min(gray.shape[:2]) // 20)
        faces = face_cascade.detectMultiScale(gray, scaleFactor=1.1, minNeighbors=6, minSize=(min_face, min_face))

        open_eyes = 0
        face_sharp = []
        for (x, y, w, h) in faces:
            face = gray[y:y + h, x:x + w]
            face_sharp.append(float(cv2.Laplacian(face, cv2.CV_64F).var()))
            upper = face[: int(h * 0.6), :]
            eyes = eye_cascade.detectMultiScale(upper, scaleFactor=1.1, minNeighbors=5, minSize=(max(8, w // 10), max(8, w // 10)))
            # The eye cascade mostly fires on open eyes, so "found an eye" ~ "eyes open".
            if len(eyes) > 0:
                open_eyes += 1

        return {
            "path": path,
            "sharpness": sharpness,
            "faces": int(len(faces)),
            "faces_open_eyes": open_eyes,
            "face_sharpness": (sum(face_sharp) / len(face_sharp)) if face_sharp else None,
        }


def batch() -> int:
    try:
        analyser = Analyser()
    except ImportError as exc:
        print(f"OpenCV is not installed ({exc})", file=sys.stderr)
        return 1

    paths = [line.strip() for line in sys.stdin if line.strip()]

    def run(path: str) -> dict:
        try:
            return analyser.analyse(path)
        except Exception as exc:  # noqa: BLE001 - report and carry on with the next file
            return {"path": path, "error": str(exc)}

    workers = max(1, (os.cpu_count() or 2) - 1)
    with ThreadPoolExecutor(max_workers=workers) as pool:
        for result in pool.map(run, paths):
            sys.stdout.write(json.dumps(result) + "\n")
            sys.stdout.flush()
    return 0


def main(argv: list[str]) -> int:
    if "--check" in argv:
        return check()
    if "--batch" in argv:
        return batch()
    print(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
