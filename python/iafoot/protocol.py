from __future__ import annotations

import json
import socket
import struct
from typing import Any

import numpy as np

# Protocole réseau
MAGIC = b"IAFT"
PROTOCOL_VERSION = 1
_PREFIX = struct.Struct("<4sII")
_DTYPES = {"f32": np.dtype("<f4"), "i32": np.dtype("<i4")}
_MAX_SECTION_BYTES = 1 << 30

class ProtocolError(Exception):
    pass

def _as_wire_array(name: str, value: Any) -> tuple[str, np.ndarray]:
    array = np.asarray(value)
    if array.dtype.kind == "f":
        return "f32", np.ascontiguousarray(array, dtype="<f4")
    if array.dtype.kind in "iub":
        return "i32", np.ascontiguousarray(array, dtype="<i4")
    raise ProtocolError(f"Tenseur '{name}' : type {array.dtype} non supporté (flottants ou entiers attendus)")

# Encodage
def encode(header: dict[str, Any], tensors: dict[str, Any] | None = None) -> bytes:
    header = dict(header)
    descriptors: dict[str, Any] = {}
    chunks: list[bytes] = []
    offset = 0
    for name, value in (tensors or {}).items():
        dtype, array = _as_wire_array(name, value)
        data = array.tobytes()
        descriptors[name] = {"dtype": dtype, "shape": list(array.shape), "offset": offset, "nbytes": len(data)}
        chunks.append(data)
        offset += len(data)
    header["tensors"] = descriptors

    header_bytes = json.dumps(header, allow_nan=False, separators=(",", ":")).encode("utf-8")
    return _PREFIX.pack(MAGIC, len(header_bytes), offset) + header_bytes + b"".join(chunks)

# Décodage
def decode(header_bytes: bytes, payload: bytes) -> tuple[dict[str, Any], dict[str, np.ndarray]]:
    header = json.loads(header_bytes.decode("utf-8"))
    tensors: dict[str, np.ndarray] = {}
    for name, descriptor in header.get("tensors", {}).items():
        dtype = _DTYPES.get(descriptor.get("dtype", "f32"))
        if dtype is None:
            raise ProtocolError(f"Tenseur '{name}' : dtype '{descriptor.get('dtype')}' inconnu")
        shape = tuple(int(dim) for dim in descriptor["shape"])
        count = int(np.prod(shape, dtype=np.int64)) if shape else 1
        start = int(descriptor["offset"])
        end = start + count * dtype.itemsize
        if start < 0 or end > len(payload):
            raise ProtocolError(f"Tenseur '{name}' hors du bloc de données")
        tensors[name] = np.frombuffer(payload, dtype=dtype, count=count, offset=start).reshape(shape).copy()
    return header, tensors

# Lecture socket
def _read_exactly(sock: socket.socket, count: int) -> bytes:
    buffer = bytearray()
    while len(buffer) < count:
        chunk = sock.recv(min(count - len(buffer), 1 << 20))
        if not chunk:
            raise ConnectionError("Connexion fermée par Unity")
        buffer += chunk
    return bytes(buffer)

def read_message(sock: socket.socket) -> tuple[dict[str, Any], dict[str, np.ndarray]]:
    header, tensors, _ = read_frame(sock)
    return header, tensors

def read_frame(sock: socket.socket) -> tuple[dict[str, Any], dict[str, np.ndarray], int]:
    magic, header_length, payload_length = _PREFIX.unpack(_read_exactly(sock, _PREFIX.size))
    if magic != MAGIC:
        raise ProtocolError("Signature 'IAFT' absente : ce n'est pas un client IA Foot")
    if header_length > _MAX_SECTION_BYTES or payload_length > _MAX_SECTION_BYTES:
        raise ProtocolError("Taille de trame démesurée")
    header_bytes = _read_exactly(sock, header_length)
    payload = _read_exactly(sock, payload_length)
    header, tensors = decode(header_bytes, payload)
    return header, tensors, _PREFIX.size + header_length + payload_length

def format_size(nbytes: int) -> str:
    if nbytes < 1024:
        return f"{nbytes} o"
    if nbytes < 1024 * 1024:
        return f"{nbytes / 1024:.1f} Ko"
    return f"{nbytes / (1024 * 1024):.2f} Mo"
