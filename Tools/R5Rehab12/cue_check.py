"""Render synthetic headphone test bursts and one fixed, non-personal Mandarin example offline."""
import argparse
import ctypes as c
import json
import math
from pathlib import Path
import random
import struct
import wave


def rms(values):
    return math.sqrt(sum(v*v for v in values)/len(values))


def wav(path, hz, channels):
    pcm = [value for row in zip(*channels) for value in row]
    if max(map(abs, pcm)) >= 32767 or rms(pcm) < 32:
        raise ValueError("silence or clipping")
    with wave.open(str(path), "wb") as stream:
        stream.setparams((len(channels), 2, hz, 0, 'NONE', 'not compressed'))
        stream.writeframes(struct.pack(f"<{len(pcm)}h", *pcm))
    with wave.open(str(path), "rb") as stream:
        buf = stream.readframes(stream.getnframes())
        decoded = struct.unpack(f"<{len(buf)//2}h", buf)
        if list(decoded) != pcm:
            raise ValueError("PCM mismatch")
        return [decoded[i::len(channels)] for i in range(len(channels))]


def spatial(folder):
    # Windowed band-limited approximation using a short moving average of noise.
    # Deliberately simple ITD/ILD stereo panning, no HRTF or hardware timing claim.
    hz = 48000
    rng = random.Random(504)
    noise = [rng.uniform(-1, 1) for _ in range(hz//6+8)]
    near = [int(9800 * sum(noise[i:i+8])/8 * math.sin(math.pi*i/(hz//6))**2)
            for i in range(hz//6)]
    lag = round(hz*.00042)
    far = [0]*lag + [int(x*.5) for x in near[:-lag]]
    result = {}
    for side, channels in [('left', [near, far]), ('right', [far, near])]:
        left, right = wav(folder/(side+'.wav'), hz, channels)
        peak = max(range(-35, 36), key=lambda dt: sum(left[i]*right[i+dt] for i in range(35, len(left)-35)))
        ratio = 20*math.log10(rms(left)/rms(right))
        sign = 1 if side=='left' else -1
        if peak != lag*sign or not 6 < sign*ratio < 6.1:
            raise RuntimeError("channel orientation")
        result[side] = dict(rightLagSamples=peak, leftMinusRightDb=round(ratio, 3), hz=hz)
    return result


def speech(folder):
    import espeakng_loader as loader
    lib = c.CDLL(loader.get_library_path())
    callback = c.CFUNCTYPE(c.c_int, c.POINTER(c.c_short), c.c_int, c.c_void_p)
    lib.espeak_Initialize.argtypes = [c.c_int, c.c_int, c.c_char_p, c.c_int]
    lib.espeak_SetSynthCallback.argtypes = [callback]
    lib.espeak_SetSynthCallback.restype = None
    lib.espeak_SetVoiceByName.argtypes = [c.c_char_p]
    lib.espeak_Synth.argtypes = [c.c_char_p, c.c_size_t, c.c_uint, c.c_int, c.c_uint, c.c_uint, c.c_void_p, c.c_void_p]
    samples = []

    @callback
    def receive(pcm, n, events):
        if pcm and n>0:
            samples.extend(pcm[:n])
        return 0

    # Synchronous in-memory synthesis. No audio device, network or microphone.
    hz = lib.espeak_Initialize(2, 0, loader.get_data_path().encode(), 0x8000)
    if hz <= 0:
        raise RuntimeError("no speech data")
    try:
        lib.espeak_SetSynthCallback(receive)
        if lib.espeak_SetVoiceByName(b"cmn") != 0:
            raise RuntimeError("no Mandarin voice")
        text = "需要休息".encode()
        if lib.espeak_Synth(text, len(text)+1, 0, 1, 0, 1, None, None) != 0 or len(samples)<hz//4:
            raise RuntimeError("speech output missing")
    finally:
        lib.espeak_Terminate()
    wav(folder/'P0.wav', hz, [samples])
    return dict(engine="espeak-ng", voice="cmn", hz=hz, frames=len(samples), phraseId="P0")


if __name__=='__main__':
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument('out', type=Path)
    args = ap.parse_args()
    args.out.mkdir(parents=True, exist_ok=True)
    report = dict(syntheticStereo=spatial(args.out), offlineTts=speech(args.out))
    print(json.dumps(report, indent=2))
