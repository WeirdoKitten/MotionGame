"""Python copies of the app's bone filters, for replaying recorded CSVs.

Each class follows its C# counterpart line by line so a replay gives the same directions the app would have shown
(checked against analysis/fixtures/filter_reference.csv, written by the Unity test
ReplayReference_WritesFilterOutputsForPython):

  OneEuro            <- OneEuroFilter.cs                (the original One Euro, one scalar signal)
  OriginalOneEuro3D  <- PoseAvatar3D, mode OneEuro      (One Euro per x/y/z component, then normalised)
  SphereOneEuro      <- BoneDirectionFilter.cs DirectionalOneEuro (tangent / uniform / directional / soft)
  BoneNoise          <- BoneDirectionFilter.cs BoneNoise.Tangent (K2: R = B^T Sigma B / L^2)
  still_covariance   <- BoneDirectionFilter.cs StillCalibrator (K1)

Only the standard library and numpy are used.
"""
import math

import numpy as np

FLOOR_VARIANCE = 9e-6  # BoneNoise.FloorVariance (3 mm per axis)
MIN_CALIBRATION_SAMPLES = 25
HOLD_TIME = 0.6  # PoseAvatar3D.HoldTime: a bone unseen longer than this restarts its filter


class OneEuro:
    """OneEuroFilter.cs."""

    def __init__(self, min_cutoff, beta, derivative_cutoff=1.0):
        self.min_cutoff, self.beta, self.derivative_cutoff = min_cutoff, beta, derivative_cutoff
        self.started = False
        self.value = 0.0
        self.derivative = 0.0
        self.last_time = 0.0

    def reset(self):
        self.started = False
        self.derivative = 0.0

    @staticmethod
    def alpha(cutoff, dt):
        tau = 1.0 / (2.0 * math.pi * cutoff)
        return 1.0 / (1.0 + tau / dt)

    def filter(self, sample, time):
        if not self.started:
            self.started = True
            self.value, self.derivative, self.last_time = sample, 0.0, time
            return self.value
        dt = time - self.last_time
        if dt <= 0:
            return self.value
        self.last_time = time
        speed = (sample - self.value) / dt
        self.derivative += self.alpha(self.derivative_cutoff, dt) * (speed - self.derivative)
        cutoff = self.min_cutoff + self.beta * abs(self.derivative)
        self.value += self.alpha(cutoff, dt) * (sample - self.value)
        return self.value


class OriginalOneEuro3D:
    """PoseAvatar3D mode OneEuro: x, y, z filtered apart, then normalised."""

    def __init__(self, fmin, beta):
        self.f = [OneEuro(fmin, beta) for _ in range(3)]

    def reset(self, z):
        for f in self.f:
            f.reset()

    def step(self, z, t, dt, noise, length):
        out = np.array([self.f[c].filter(float(z[c]), t) for c in range(3)])
        n = np.linalg.norm(out)
        return out / n if n * n > 1e-6 else np.array(z, dtype=float)


class BoneNoise:
    """Noise covariance of one bone vector (m^2) and its mean length (m)."""

    def __init__(self, sigma, length, calibrated=True):
        self.sigma = np.array(sigma, dtype=float).reshape(3, 3)
        self.length = float(length)
        self.calibrated = calibrated

    @staticmethod
    def from_six(six, length):
        xx, xy, xz, yy, yz, zz = six
        return BoneNoise([[xx, xy, xz], [xy, yy, yz], [xz, yz, zz]], length)

    def tangent(self, e1, e2, length):
        l2 = max(length, 0.03) ** 2
        s = self.sigma
        return e1 @ s @ e1 / l2, e1 @ s @ e2 / l2, e2 @ s @ e2 / l2


def still_covariance(vectors):
    """StillCalibrator: vectors is a list of bone vectors (3,) or None for a missed sample. Returns (sigma 3x3, mean
    length, number of differences) or None when there are fewer than MIN_CALIBRATION_SAMPLES differences."""
    acc = np.zeros((3, 3))
    count = 0
    lengths = []
    last = None
    for v in vectors:
        if v is None:
            last = None
            continue
        v = np.asarray(v, dtype=float)
        lengths.append(np.linalg.norm(v))
        if last is not None:
            d = v - last
            acc += np.outer(d, d)
            count += 1
        last = v
    if count < MIN_CALIBRATION_SAMPLES:
        return None
    sigma = acc / (2 * count) + np.eye(3) * FLOOR_VARIANCE
    return sigma, float(np.mean(lengths)), count


def _cross(a, b):
    # Unity's Vector3.Cross (same formula as the right-handed one; Unity's axes are left-handed).
    return np.array([a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]])


def _normalized(v):
    n = np.linalg.norm(v)
    return v / n if n > 1e-12 else v


def eigen2(a, b, d):
    mean = 0.5 * (a + d)
    rad = math.sqrt(0.25 * (a - d) * (a - d) + b * b)
    l1, l2 = mean + rad, max(0.0, mean - rad)
    if rad <= 1e-6 * abs(mean):
        c, s = 1.0, 0.0
    elif abs(b) > 1e-18:
        c, s = l1 - d, b
        n = math.hypot(c, s)
        c, s = c / n, s / n
    elif a >= d:
        c, s = 1.0, 0.0
    else:
        c, s = 0.0, 1.0
    return l1, l2, c, s


def sphere_log(u, z):
    cos = min(1.0, max(-1.0, float(u @ z)))
    perp = z - cos * u
    m = np.linalg.norm(perp)
    return np.zeros(3) if m < 1e-7 else perp * (math.acos(cos) / m)


def _rotate(v, axis, angle):
    # Rodrigues; axis is unit.
    c, s = math.cos(angle), math.sin(angle)
    return v * c + _cross(axis, v) * s + axis * (axis @ v) * (1 - c)


def _ratio(r, gamma):
    """r ** gamma with the exact shortcuts the C# code takes (0 -> 1, 1 -> r)."""
    return 1.0 if gamma == 0 else r if gamma == 1 else r ** gamma


def _threshold(mean, s, lam):
    """mean (s/mean) ** lam with the C# shortcuts (0 -> mean, 1 -> s)."""
    return mean if lam == 0 else s if lam == 1 else mean * (s / mean) ** lam


class SphereOneEuro:
    """DirectionalOneEuro. mode: 'tangent' (k forced to 0, uniform), 'uniform', 'directional', 'soft' (gamma, speed
    threshold from sigma_mean) or 'threshold' (gamma and lambda): f_i = fmin (s_mean/s_i)^gamma
    + beta max(0, |w_i| - k s_thr,i/dt), s_thr,i = s_mean (s_i/s_mean)^lambda."""

    DERIVATIVE_CUTOFF = 1.0

    def __init__(self, fmin, beta, k, mode, gamma=0.0, lam=0.0):
        self.fmin, self.beta, self.k, self.mode = fmin, beta, (0.0 if mode == "tangent" else k), mode
        self.gamma = {"directional": 1.0, "soft": gamma, "threshold": gamma}.get(mode, 0.0)
        self.lam = {"directional": 1.0, "threshold": lam}.get(mode, 0.0)
        self.initialized = False
        self.d = np.array([0.0, -1.0, 0.0])
        self.e1 = np.array([1.0, 0.0, 0.0])
        self.e2 = np.array([0.0, 0.0, 1.0])
        self.w1 = self.w2 = 0.0

    def reset(self, z):
        self.d = _normalized(np.asarray(z, dtype=float))
        helper = np.array([0.0, 1.0, 0.0]) if abs(self.d[1]) < 0.9 else np.array([1.0, 0.0, 0.0])
        self.e1 = _normalized(_cross(helper, self.d))
        self.e2 = _cross(self.d, self.e1)
        self.w1 = self.w2 = 0.0
        self.initialized = True

    @staticmethod
    def alpha(cutoff, dt):
        tau = 1.0 / (2.0 * math.pi * max(cutoff, 1e-6))
        return 1.0 / (1.0 + tau / dt)

    def update(self, z, dt, noise, length):
        if not self.initialized:
            self.reset(z)
            return
        if dt <= 0:
            return
        z = np.asarray(z, dtype=float)
        log = sphere_log(self.d, z)
        n1, n2 = float(log @ self.e1), float(log @ self.e2)
        r11, r12, r22 = noise.tangent(self.e1, self.e2, length)
        l1, l2, c, s = eigen2(r11, r12, r22)
        mean = max(math.sqrt(0.5 * (l1 + l2)), 1e-6)
        s1, s2 = max(math.sqrt(l1), 1e-6), max(math.sqrt(l2), 1e-6)
        t1, t2 = _threshold(mean, s1, self.lam), _threshold(mean, s2, self.lam)
        g1, g2 = _ratio(mean / s1, self.gamma), _ratio(mean / s2, self.gamma)
        ad = self.alpha(self.DERIVATIVE_CUTOFF, dt)
        self.w1 += ad * (n1 / dt - self.w1)
        self.w2 += ad * (n2 / dt - self.w2)
        o1, o2 = c * self.w1 + s * self.w2, -s * self.w1 + c * self.w2
        v1, v2 = c * n1 + s * n2, -s * n1 + c * n2
        f1 = self.fmin * g1 + self.beta * max(0.0, abs(o1) - self.k * t1 / dt)
        f2 = self.fmin * g2 + self.beta * max(0.0, abs(o2) - self.k * t2 / dt)
        x1, x2 = self.alpha(f1, dt) * v1, self.alpha(f2, dt) * v2
        b1, b2 = c * x1 - s * x2, s * x1 + c * x2
        self._move(b1 * self.e1 + b2 * self.e2)

    def _move(self, w):
        angle = float(np.linalg.norm(w))
        if angle < 1e-9:
            return
        axis = _cross(self.d, w / angle)
        if axis @ axis < 1e-12:
            return
        axis = _normalized(axis)
        # Quaternion.AngleAxis rotates by the left-hand rule in Unity's left-handed axes, which is the same matrix
        # as Rodrigues' formula with Unity's cross product.
        self.d = _normalized(_rotate(self.d, axis, angle))
        e1 = _rotate(self.e1, axis, angle)
        self.e1 = _normalized(e1 - (e1 @ self.d) * self.d)
        self.e2 = _cross(self.d, self.e1)

    def step(self, z, t, dt, noise, length):
        self.update(z, dt, noise, length)
        return self.d.copy()


FAMILIES = ("mentah", "asli", "singgung", "seragam", "berarah", "lunak", "ambang")
SPHERE_FAMILIES = ("singgung", "seragam", "berarah", "lunak", "ambang")


def make_filter(family, fmin=0.0, beta=0.0, k=1.0, gamma=0.5, lam=0.5):
    """gamma: lunak's base split (ambang runs with gamma 0 here; replay(base_gamma=...) sets it). lam: ambang's threshold."""
    if family == "asli":
        return OriginalOneEuro3D(fmin, beta)
    if family in SPHERE_FAMILIES:
        mode = {"singgung": "tangent", "seragam": "uniform", "berarah": "directional", "lunak": "soft",
                "ambang": "threshold"}[family]
        return SphereOneEuro(fmin, beta, k, mode, gamma if family == "lunak" else 0.0, lam)
    if family == "mentah":
        return None
    raise ValueError(family)


def replay(family, fmin, beta, k, times, vectors, noise, world=None, gamma=0.5, lam=0.5, base_gamma=None):
    """Runs one filter over one bone, the way PoseAvatar3D.UpdateBones does.

    times: pose times (s) of the rows where the model found the body, in order. vectors: the bone vector (3,) for
    each of those rows, or None when the bone was not seen. world: False for rows without world landmarks (the app
    then forgets the last bone time, so the next step is 0). Rows where the model found nobody are left out by the
    caller (the app keeps the last pose then). Returns an (n, 3) array of filtered directions (NaN where the bone was
    not seen)."""
    out = np.full((len(times), 3), np.nan)
    flt = make_filter(family, fmin, beta, k, gamma, lam)
    if base_gamma is not None:
        flt.gamma = base_gamma
    seen = False
    unseen_age = 0.0
    last_time = None
    for i, (t, v) in enumerate(zip(times, vectors)):
        if world is not None and not world[i]:
            last_time = None
            continue
        step = min(max(t - last_time, 0.0), 0.5) if last_time is not None else 0.0
        last_time = t
        if v is None:
            if seen:
                unseen_age += step
            continue
        v = np.asarray(v, dtype=float)
        length = float(np.linalg.norm(v))
        z = v / length
        nz = noise[i] if isinstance(noise, list) else noise
        restart = (not seen) or unseen_age > HOLD_TIME
        length_for_noise = nz.length if nz.calibrated else length
        if flt is None:
            o = z
        elif isinstance(flt, OriginalOneEuro3D):
            if restart:
                flt.reset(z)
            o = flt.step(z, t, step, nz, length_for_noise)
        else:
            if restart:
                flt.reset(z)
                o = flt.d.copy()
            else:
                o = flt.step(z, t, step, nz, length_for_noise)
        out[i] = o
        seen = True
        unseen_age = 0.0
    return out


# ---------------------------------------------------------------------------------------------------------------
# The same filters for many settings at once (numpy over the settings axis), so a whole parameter grid replays in
# one pass over the samples. Tested equal to the scalar classes above.

def _alpha_vec(cutoff, dt):
    tau = 1.0 / (2.0 * np.pi * np.maximum(cutoff, 1e-6))
    return 1.0 / (1.0 + tau / dt)


def _cross_rows(a, b):
    return np.stack([a[:, 1] * b[:, 2] - a[:, 2] * b[:, 1],
                     a[:, 2] * b[:, 0] - a[:, 0] * b[:, 2],
                     a[:, 0] * b[:, 1] - a[:, 1] * b[:, 0]], axis=1)


def _norm_rows(v):
    n = np.linalg.norm(v, axis=1, keepdims=True)
    return np.where(n > 1e-12, v / np.where(n > 1e-12, n, 1.0), v)


class GridOriginalOneEuro3D:
    def __init__(self, fmin, beta):
        self.fmin = np.asarray(fmin, dtype=float)
        self.beta = np.asarray(beta, dtype=float)
        g = len(self.fmin)
        self.started = False
        self.value = np.zeros((g, 3))
        self.deriv = np.zeros((g, 3))
        self.last_time = 0.0

    def reset(self, z):
        self.started = False
        self.deriv[:] = 0.0

    def step(self, z, t, dt, noise, length):
        z = np.asarray(z, dtype=float)
        if not self.started:
            self.started = True
            self.value[:] = z
            self.deriv[:] = 0.0
            self.last_time = t
        else:
            d = t - self.last_time
            if d > 0:
                self.last_time = t
                speed = (z[None, :] - self.value) / d
                self.deriv += OneEuro.alpha(1.0, d) * (speed - self.deriv)
                cutoff = self.fmin[:, None] + self.beta[:, None] * np.abs(self.deriv)
                self.value += _alpha_vec(cutoff, d) * (z[None, :] - self.value)
        n = np.linalg.norm(self.value, axis=1, keepdims=True)
        return np.where(n * n > 1e-6, self.value / np.where(n > 0, n, 1.0), z[None, :])


class GridSphereOneEuro:
    """SphereOneEuro for settings (fmin[i], beta[i], k[i], gamma[i], lam[i])."""

    def __init__(self, fmin, beta, k, gamma, lam):
        self.fmin = np.asarray(fmin, dtype=float)
        self.beta = np.asarray(beta, dtype=float)
        self.k = np.asarray(k, dtype=float)
        self.gamma = np.asarray(gamma, dtype=float)
        self.lam = np.asarray(lam, dtype=float)
        g = len(self.fmin)
        self.d = np.zeros((g, 3)); self.e1 = np.zeros((g, 3)); self.e2 = np.zeros((g, 3))
        self.w1 = np.zeros(g); self.w2 = np.zeros(g)

    def reset(self, z):
        d = _normalized(np.asarray(z, dtype=float))
        helper = np.array([0.0, 1.0, 0.0]) if abs(d[1]) < 0.9 else np.array([1.0, 0.0, 0.0])
        e1 = _normalized(_cross(helper, d))
        self.d[:] = d; self.e1[:] = e1; self.e2[:] = _cross(d, e1)
        self.w1[:] = 0.0; self.w2[:] = 0.0

    def step(self, z, t, dt, noise, length):
        """noise: a BoneNoise for every setting, or an array (g, 3, 3) of covariances with length an array (g,)."""
        if dt <= 0:
            return self.d.copy()
        z = np.asarray(z, dtype=float)
        cos = np.clip(self.d @ z, -1.0, 1.0)
        perp = z[None, :] - cos[:, None] * self.d
        m = np.linalg.norm(perp, axis=1)
        scale = np.where(m < 1e-7, 0.0, np.arccos(cos) / np.where(m < 1e-7, 1.0, m))
        log = perp * scale[:, None]
        n1 = np.einsum("ij,ij->i", log, self.e1); n2 = np.einsum("ij,ij->i", log, self.e2)
        if isinstance(noise, np.ndarray):
            l2 = np.maximum(length, 0.03) ** 2
            se1 = np.einsum("gi,gij->gj", self.e1, noise); se2 = np.einsum("gi,gij->gj", self.e2, noise)
        else:
            l2 = max(length, 0.03) ** 2
            se1 = self.e1 @ noise.sigma; se2 = self.e2 @ noise.sigma
        r11 = np.einsum("ij,ij->i", se1, self.e1) / l2
        r12 = np.einsum("ij,ij->i", se1, self.e2) / l2
        r22 = np.einsum("ij,ij->i", se2, self.e2) / l2
        mean = 0.5 * (r11 + r22)
        rad = np.sqrt(0.25 * (r11 - r22) ** 2 + r12 ** 2)
        lam1 = mean + rad; lam2 = np.maximum(0.0, mean - rad)
        degenerate = rad <= 1e-6 * np.abs(mean)
        use_b = ~degenerate & (np.abs(r12) > 1e-18)
        c = np.where(use_b, lam1 - r22, np.where(r11 >= r22, 1.0, 0.0))
        sn = np.where(use_b, r12, np.where(r11 >= r22, 0.0, 1.0))
        c = np.where(degenerate, 1.0, c); sn = np.where(degenerate, 0.0, sn)
        nn = np.hypot(c, sn); c = c / nn; sn = sn / nn
        smean = np.maximum(np.sqrt(0.5 * (lam1 + lam2)), 1e-6)
        s1 = np.maximum(np.sqrt(lam1), 1e-6); s2 = np.maximum(np.sqrt(lam2), 1e-6)
        lam = self.lam
        t1 = np.where(lam == 0, smean, np.where(lam == 1, s1, smean * (s1 / smean) ** lam))
        t2 = np.where(lam == 0, smean, np.where(lam == 1, s2, smean * (s2 / smean) ** lam))
        g = self.gamma
        g1 = np.where(g == 0, 1.0, np.where(g == 1, smean / s1, (smean / s1) ** g))
        g2 = np.where(g == 0, 1.0, np.where(g == 1, smean / s2, (smean / s2) ** g))
        ad = OneEuro.alpha(1.0, dt)
        self.w1 += ad * (n1 / dt - self.w1); self.w2 += ad * (n2 / dt - self.w2)
        o1 = c * self.w1 + sn * self.w2; o2 = -sn * self.w1 + c * self.w2
        v1 = c * n1 + sn * n2; v2 = -sn * n1 + c * n2
        f1 = self.fmin * g1 + self.beta * np.maximum(0.0, np.abs(o1) - self.k * t1 / dt)
        f2 = self.fmin * g2 + self.beta * np.maximum(0.0, np.abs(o2) - self.k * t2 / dt)
        x1 = _alpha_vec(f1, dt) * v1; x2 = _alpha_vec(f2, dt) * v2
        b1 = c * x1 - sn * x2; b2 = sn * x1 + c * x2
        w = b1[:, None] * self.e1 + b2[:, None] * self.e2
        angle = np.linalg.norm(w, axis=1)
        move = angle >= 1e-9
        if np.any(move):
            wn = w / np.where(move, angle, 1.0)[:, None]
            axis = _cross_rows(self.d, wn)
            an = np.linalg.norm(axis, axis=1)
            move &= an * an >= 1e-12
            axis = axis / np.where(an > 0, an, 1.0)[:, None]
            ca = np.cos(angle)[:, None]; sa = np.sin(angle)[:, None]

            def rot(v):
                return v * ca + _cross_rows(axis, v) * sa + axis * np.einsum("ij,ij->i", axis, v)[:, None] * (1 - ca)
            d_new = _norm_rows(rot(self.d))
            e1 = rot(self.e1)
            e1 = _norm_rows(e1 - np.einsum("ij,ij->i", e1, d_new)[:, None] * d_new)
            e2 = _cross_rows(d_new, e1)
            mv = move[:, None]
            self.d = np.where(mv, d_new, self.d); self.e1 = np.where(mv, e1, self.e1); self.e2 = np.where(mv, e2, self.e2)
        return self.d.copy()


def sphere_gamma(family, setting):
    """Base-split gamma of a tangent-plane family: 1 for berarah, the setting's 4th number for lunak and ambang
    (default 0.5 for lunak, 0 for ambang), else 0. Settings are (fmin, beta, k[, gamma[, lambda]])."""
    if family == "berarah":
        return 1.0
    if family in ("lunak", "ambang"):
        return setting[3] if len(setting) > 3 else (0.5 if family == "lunak" else 0.0)
    return 0.0


def sphere_lambda(family, setting):
    """Speed-threshold lambda: 1 for berarah, the setting's 5th number (default 0.5) for ambang, else 0."""
    if family == "berarah":
        return 1.0
    if family == "ambang":
        return setting[4] if len(setting) > 4 else 0.5
    return 0.0


def replay_grid(family, settings, times, vectors, noise, world=None):
    """replay() for many settings of one family at once. settings: list of (fmin, beta, k[, gamma]). noise: a BoneNoise, or a
    list with one BoneNoise per row (e.g. per-orientation calibration). Returns (len(settings), n, 3)."""
    g = len(settings)
    out = np.full((g, len(times), 3), np.nan)
    fmin = [s[0] for s in settings]; beta = [s[1] for s in settings]; k = [s[2] for s in settings]
    if family == "asli":
        flt = GridOriginalOneEuro3D(fmin, beta)
    elif family in SPHERE_FAMILIES:
        flt = GridSphereOneEuro(fmin, beta, [0.0 if family == "singgung" else x for x in k],
                                [sphere_gamma(family, st) for st in settings], [sphere_lambda(family, st) for st in settings])
    elif family == "mentah":
        flt = None
    else:
        raise ValueError(family)
    seen = False
    unseen_age = 0.0
    last_time = None
    per_row = isinstance(noise, list)
    for i, (t, v) in enumerate(zip(times, vectors)):
        if world is not None and not world[i]:
            last_time = None
            continue
        step = min(max(t - last_time, 0.0), 0.5) if last_time is not None else 0.0
        last_time = t
        if v is None:
            if seen:
                unseen_age += step
            continue
        v = np.asarray(v, dtype=float)
        length = float(np.linalg.norm(v))
        z = v / length
        nz = noise[i] if per_row else noise
        restart = (not seen) or unseen_age > HOLD_TIME
        length_for_noise = nz.length if nz.calibrated else length
        if flt is None:
            out[:, i] = z
        elif isinstance(flt, GridOriginalOneEuro3D):
            if restart:
                flt.reset(z)
            out[:, i] = flt.step(z, t, step, nz, length_for_noise)
        else:
            if restart:
                flt.reset(z)
                out[:, i] = flt.d
            else:
                out[:, i] = flt.step(z, t, step, nz, length_for_noise)
        seen = True
        unseen_age = 0.0
    return out


def replay_sphere_multi(settings, times, vectors, sources, world=None):
    """All tangent-plane One Euro settings of one bone in a single pass. settings: list of
    (fmin, beta, k, gamma, lambda, source) where source indexes `sources`, each a BoneNoise or a per-row list.
    Same result as replay_grid per family (tested). Returns (len(settings), n, 3)."""
    g = len(settings)
    out = np.full((g, len(times), 3), np.nan)
    flt = GridSphereOneEuro([s_[0] for s_ in settings], [s_[1] for s_ in settings], [s_[2] for s_ in settings],
                            [s_[3] for s_ in settings], [s_[4] for s_ in settings])
    src = np.array([s_[5] for s_ in settings])
    seen = False
    unseen_age = 0.0
    last_time = None
    for i, (t, v) in enumerate(zip(times, vectors)):
        if world is not None and not world[i]:
            last_time = None
            continue
        step = min(max(t - last_time, 0.0), 0.5) if last_time is not None else 0.0
        last_time = t
        if v is None:
            if seen:
                unseen_age += step
            continue
        v = np.asarray(v, dtype=float)
        length = float(np.linalg.norm(v))
        z = v / length
        now = [x[i] if isinstance(x, list) else x for x in sources]
        sig = np.stack([n.sigma for n in now])[src]
        lens = np.array([n.length if n.calibrated else length for n in now])[src]
        if (not seen) or unseen_age > HOLD_TIME:
            flt.reset(z)
            out[:, i] = flt.d
        else:
            out[:, i] = flt.step(z, t, step, sig, lens)
        seen = True
        unseen_age = 0.0
    return out
