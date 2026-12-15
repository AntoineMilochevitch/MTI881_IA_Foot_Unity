from __future__ import annotations

import itertools
import math
from dataclasses import dataclass, field
from typing import Any, Sequence

import numpy as np

_counter = itertools.count()

def _unique(prefix: str) -> str:
    return f"{prefix}{next(_counter)}"

# Export des modèles
@dataclass
class ModelExport:

    spec: dict[str, Any]
    tensors: dict[str, np.ndarray] = field(default_factory=dict)
    check: tuple[np.ndarray, np.ndarray] | None = None

    def predict(self, observation: Sequence[float]) -> np.ndarray:
        return _predict(self.spec, self.tensors, np.asarray(observation, dtype=np.float32))

    def with_input_norm(self, mean: Sequence[float], std: Sequence[float], clip: float = 10.0) -> ModelExport:
        prefix = _unique("norm")
        spec = dict(self.spec)
        spec["input_norm"] = {"mean": f"{prefix}.mean", "std": f"{prefix}.std", "clip": float(clip)}
        tensors = dict(self.tensors)
        tensors[f"{prefix}.mean"] = np.asarray(mean, dtype=np.float32)
        tensors[f"{prefix}.std"] = np.asarray(std, dtype=np.float32)
        return ModelExport(spec, tensors, None)

    def with_check(self, observation: Sequence[float], expected: Sequence[float] | None = None) -> ModelExport:
        observation = np.asarray(observation, dtype=np.float32)
        output = self.predict(observation) if expected is None else np.asarray(expected, dtype=np.float32)
        return ModelExport(self.spec, self.tensors, (observation, output))

@dataclass
class DecoderExport:
    spec: dict[str, Any]
    tensors: dict[str, np.ndarray] = field(default_factory=dict)

# Réseaux
def mlp(weights: Sequence[np.ndarray], biases: Sequence[np.ndarray | None], activations: Sequence[str | None]) -> ModelExport:
    if not (len(weights) == len(biases) == len(activations)):
        raise ValueError("weights, biases et activations doivent avoir la même longueur")

    prefix = _unique("mlp")
    layers: list[dict[str, Any]] = []
    tensors: dict[str, np.ndarray] = {}
    for i, (weight, bias, activation) in enumerate(zip(weights, biases, activations)):
        layer: dict[str, Any] = {"type": "dense", "weight": f"{prefix}.{i}.weight"}
        tensors[layer["weight"]] = np.asarray(weight, dtype=np.float32)
        if bias is not None:
            layer["bias"] = f"{prefix}.{i}.bias"
            tensors[layer["bias"]] = np.asarray(bias, dtype=np.float32)
        if activation:
            layer["activation"] = activation
        layers.append(layer)
    return ModelExport({"type": "sequential", "layers": layers}, tensors)

def linear(weight: np.ndarray, bias: np.ndarray | None = None) -> ModelExport:
    prefix = _unique("linear")
    spec: dict[str, Any] = {"type": "linear", "weight": f"{prefix}.weight"}
    tensors = {spec["weight"]: np.asarray(weight, dtype=np.float32)}
    if bias is not None:
        spec["bias"] = f"{prefix}.bias"
        tensors[spec["bias"]] = np.asarray(bias, dtype=np.float32)
    return ModelExport(spec, tensors)

def from_torch(module: Any, check: bool = True) -> ModelExport:
    import torch
    from torch import nn

    prefix = _unique("torch")
    layers: list[dict[str, Any]] = []
    tensors: dict[str, np.ndarray] = {}

    def array(parameter: Any) -> np.ndarray:
        return parameter.detach().cpu().numpy().astype(np.float32)

    def visit(layer: Any) -> None:
        index = len(layers)
        if isinstance(layer, nn.Sequential):
            for child in layer:
                visit(child)
        elif isinstance(layer, nn.Linear):
            spec: dict[str, Any] = {"type": "dense", "weight": f"{prefix}.{index}.weight"}
            tensors[spec["weight"]] = array(layer.weight)
            if layer.bias is not None:
                spec["bias"] = f"{prefix}.{index}.bias"
                tensors[spec["bias"]] = array(layer.bias)
            layers.append(spec)
        elif isinstance(layer, nn.LayerNorm):
            if len(layer.normalized_shape) != 1 or not layer.elementwise_affine:
                raise NotImplementedError("LayerNorm : seule la version 1D avec poids est gérée")
            spec = {"type": "layer_norm", "weight": f"{prefix}.{index}.weight", "eps": float(layer.eps)}
            tensors[spec["weight"]] = array(layer.weight)
            if layer.bias is not None:
                spec["bias"] = f"{prefix}.{index}.bias"
                tensors[spec["bias"]] = array(layer.bias)
            layers.append(spec)
        elif isinstance(layer, (nn.Identity, nn.Dropout, nn.Flatten)):
            pass
        elif isinstance(layer, nn.LeakyReLU):
            layers.append({"type": "activation", "function": "leaky_relu", "negative_slope": float(layer.negative_slope)})
        elif isinstance(layer, nn.ELU):
            layers.append({"type": "activation", "function": "elu", "alpha": float(layer.alpha)})
        elif isinstance(layer, nn.GELU):
            if layer.approximate != "none":
                raise NotImplementedError("GELU : seule la version exacte (approximate='none') est gérée")
            layers.append({"type": "activation", "function": "gelu"})
        elif isinstance(layer, nn.Softplus):
            if layer.beta != 1:
                raise NotImplementedError("Softplus : seul beta=1 est géré")
            layers.append({"type": "activation", "function": "softplus"})
        elif type(layer) in _torch_activations(nn):
            layers.append({"type": "activation", "function": _torch_activations(nn)[type(layer)]})
        else:
            raise NotImplementedError(
                f"Couche PyTorch non gérée : {type(layer).__name__}. Ajoutez un type de couche des deux côtés "
                "(LayerFactory.Register en C#, from_torch en Python) ou exportez un modèle 'sequential' à la main."
            )

    visit(module)
    first_dense = next((layer for layer in layers if layer["type"] == "dense"), None)
    if first_dense is None:
        raise ValueError("Le réseau ne contient aucune couche Linear")
    input_size = int(tensors[first_dense["weight"]].shape[1])
    export = ModelExport({"type": "sequential", "input_size": input_size, "layers": layers}, tensors)

    if check:
        was_training = module.training
        module.eval()
        example = torch.randn(input_size)
        with torch.no_grad():
            expected = module(example)
        module.train(was_training)
        export.check = (example.numpy().astype(np.float32), expected.numpy().astype(np.float32))
    return export

def _torch_activations(nn: Any) -> dict[type, str]:
    return {nn.ReLU: "relu", nn.Tanh: "tanh", nn.Sigmoid: "sigmoid", nn.SiLU: "silu", nn.Softmax: "softmax"}

# Arbres et ensembles
def decision_tree(feature: Sequence[int], threshold: Sequence[float], left: Sequence[int], right: Sequence[int],
                  value: np.ndarray) -> ModelExport:
    prefix = _unique("tree")
    tensors = {
        f"{prefix}.feature": np.asarray(feature, dtype=np.int32),
        f"{prefix}.threshold": np.asarray(threshold, dtype=np.float32),
        f"{prefix}.left": np.asarray(left, dtype=np.int32),
        f"{prefix}.right": np.asarray(right, dtype=np.int32),
        f"{prefix}.value": np.asarray(value, dtype=np.float32),
    }
    if tensors[f"{prefix}.value"].ndim != 2:
        raise ValueError("value doit être de forme [noeuds, sorties]")
    spec = {"type": "decision_tree", **{key.split(".")[1]: key for key in tensors}}
    return ModelExport(spec, tensors)

def from_sklearn_tree(estimator: Any) -> ModelExport:
    tree = estimator.tree_
    value = np.asarray(tree.value, dtype=np.float64)
    if hasattr(estimator, "classes_"):
        if value.shape[1] != 1:
            raise NotImplementedError("Classifieur multi-sorties non géré")
        value = value[:, 0, :]
        value = value / np.maximum(value.sum(axis=1, keepdims=True), 1e-12)
    else:
        value = value[:, :, 0]

    feature = np.where(tree.children_left < 0, 0, tree.feature)
    return decision_tree(feature, tree.threshold, tree.children_left, tree.children_right, value)

def ensemble(models: Sequence[ModelExport], aggregate: str = "mean", weights: Sequence[float] | None = None,
             bias: Sequence[float] | None = None) -> ModelExport:
    if aggregate not in ("mean", "sum"):
        raise ValueError("aggregate doit valoir 'mean' ou 'sum'")
    spec: dict[str, Any] = {"type": "ensemble", "aggregate": aggregate, "models": [model.spec for model in models]}
    tensors: dict[str, np.ndarray] = {}
    for model in models:
        tensors.update(model.tensors)
    prefix = _unique("ensemble")
    if weights is not None:
        spec["weights"] = f"{prefix}.weights"
        tensors[spec["weights"]] = np.asarray(weights, dtype=np.float32)
    if bias is not None:
        spec["bias"] = f"{prefix}.bias"
        tensors[spec["bias"]] = np.asarray(bias, dtype=np.float32)
    return ModelExport(spec, tensors)

def from_sklearn_forest(estimator: Any) -> ModelExport:
    return ensemble([from_sklearn_tree(tree) for tree in estimator.estimators_], aggregate="mean")

def constant(value: Sequence[float]) -> ModelExport:
    return ModelExport({"type": "constant", "value": [float(v) for v in value]})

# Décodeurs
def direct_decoder(log_std: float | Sequence[float] = -0.7, deterministic: bool = False) -> DecoderExport:
    values = [float(log_std)] if np.isscalar(log_std) else [float(v) for v in log_std]
    return DecoderExport({"type": "direct", "log_std": values, "deterministic": bool(deterministic)})

def discrete_decoder(actions: np.ndarray, mode: str = "argmax", epsilon: float = 0.1,
                     temperature: float = 1.0) -> DecoderExport:
    if mode not in ("argmax", "epsilon_greedy", "softmax"):
        raise ValueError("mode doit valoir 'argmax', 'epsilon_greedy' ou 'softmax'")
    name = _unique("actions")
    spec = {"type": "discrete", "actions": name, "mode": mode, "epsilon": float(epsilon), "temperature": float(temperature)}
    return DecoderExport(spec, {name: np.asarray(actions, dtype=np.float32)})

def foot_action_table() -> np.ndarray:
    rows = [[0, 0, 0, 0, 0, 0, 0]]
    directions = [(math.cos(k * math.pi / 4), math.sin(k * math.pi / 4)) for k in range(8)]
    rows += [[x, z, 0, 0, 0, 0, 0] for x, z in directions]
    rows += [[x, z, 1, 1, 0, 0, 0] for x, z in directions]
    rows += [[1, 0, 1, -0.5, 0, 0, 0], [1, 0, 0, 0, 0, 1, 0], [0, 0, 0, 0, 0, 0, 1]]
    return np.asarray(rows, dtype=np.float32)

_erf = np.vectorize(math.erf, otypes=[np.float64])

# Prédiction Python
def _softmax(x: np.ndarray) -> np.ndarray:
    e = np.exp(x - x.max())
    return e / e.sum()

def _activate(name: str | None, x: np.ndarray, spec: dict[str, Any]) -> np.ndarray:
    if not name or name in ("identity", "linear", "none"):
        return x
    if name == "relu":
        return np.maximum(x, 0)
    if name == "tanh":
        return np.tanh(x)
    if name == "sigmoid":
        return 1 / (1 + np.exp(-x))
    if name == "softplus":
        return np.where(x > 20, x, np.log1p(np.exp(np.minimum(x, 20))))
    if name in ("silu", "swish"):
        return x / (1 + np.exp(-x))
    if name == "gelu":
        return 0.5 * x * (1 + _erf(x / math.sqrt(2)))
    if name == "softmax":
        return _softmax(x)
    if name == "leaky_relu":
        return np.where(x > 0, x, spec.get("negative_slope", 0.01) * x)
    if name == "elu":
        return np.where(x > 0, x, spec.get("alpha", 1.0) * (np.exp(np.minimum(x, 0)) - 1))
    raise NotImplementedError(f"Activation inconnue : {name}")

def _resolve(reference: Any, tensors: dict[str, np.ndarray]) -> np.ndarray:
    return tensors[reference] if isinstance(reference, str) else np.asarray(reference, dtype=np.float32)

def _predict(spec: dict[str, Any], tensors: dict[str, np.ndarray], x: np.ndarray) -> np.ndarray:
    x = x.astype(np.float64)
    if "input_norm" in spec:
        norm = spec["input_norm"]
        std = np.maximum(_resolve(norm["std"], tensors), 1e-6)
        x = np.clip((x - _resolve(norm["mean"], tensors)) / std, -norm.get("clip", 10.0), norm.get("clip", 10.0))

    kind = spec["type"]
    if kind == "linear":
        y = _resolve(spec["weight"], tensors).astype(np.float64) @ x
        if "bias" in spec:
            y = y + _resolve(spec["bias"], tensors)
    elif kind in ("sequential", "mlp"):
        y = x
        for layer in spec["layers"]:
            layer_type = layer.get("type", "dense")
            if layer_type in ("dense", "linear"):
                y = _resolve(layer["weight"], tensors).astype(np.float64) @ y
                if "bias" in layer:
                    y = y + _resolve(layer["bias"], tensors)
                y = _activate(layer.get("activation"), y, layer)
            elif layer_type == "activation":
                y = _activate(layer.get("function") or layer.get("activation"), y, layer)
            elif layer_type == "layer_norm":
                y = (y - y.mean()) / np.sqrt(y.var() + layer.get("eps", 1e-5)) * _resolve(layer["weight"], tensors)
                if "bias" in layer:
                    y = y + _resolve(layer["bias"], tensors)
            else:
                raise NotImplementedError(f"Type de couche inconnu : {layer_type}")
    elif kind == "decision_tree":
        feature, threshold = _resolve(spec["feature"], tensors), _resolve(spec["threshold"], tensors)
        left, right = _resolve(spec["left"], tensors), _resolve(spec["right"], tensors)
        node = 0
        while left[node] >= 0:
            node = int(left[node] if np.float32(x[int(feature[node])]) <= np.float32(threshold[node]) else right[node])
        y = _resolve(spec["value"], tensors)[node]
    elif kind == "ensemble":
        outputs = [_predict(model, tensors, x.astype(np.float32)) for model in spec["models"]]
        weights = _resolve(spec["weights"], tensors) if "weights" in spec else np.ones(len(outputs))
        if spec.get("aggregate", "mean") == "mean":
            weights = weights / len(outputs)
        y = sum(w * out for w, out in zip(weights, outputs))
        if "bias" in spec:
            y = y + _resolve(spec["bias"], tensors)
    elif kind == "constant":
        y = _resolve(spec["value"], tensors)
    else:
        raise NotImplementedError(f"Type de modèle inconnu : {kind}")
    return np.asarray(y, dtype=np.float32)
