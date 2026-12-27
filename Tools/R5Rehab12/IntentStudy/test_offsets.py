"""Algebraic regression tests for arbitrary-frequency spatial features, using no training data."""

import unittest

import numpy as np
from offsets import basis


class Projection(unittest.TestCase):
    def test_integer_periods_reduce_to_original(self):
        for n in (50, 100, 150, 250):
            freq = (10.0, 20.0)
            direct = np.exp(2j * np.pi * np.outer(np.arange(n) / 250, freq))
            np.testing.assert_allclose(basis(n, freq), direct, rtol=1e-10, atol=1e-10)

    def test_arbitrary_phase_gain_and_dc(self):
        rng = np.random.default_rng(3105)
        for n in (50, 100, 150, 250):
            for _ in range(20):
                f = rng.uniform([8.8, 17.8], [11.2, 22.2])
                phase = rng.uniform(-np.pi, np.pi, 2)
                height = rng.uniform(0.2, 20, 2)
                t = np.arange(n) / 250
                y = np.cos(2 * np.pi * np.outer(t, f) + phase) @ height + rng.uniform(
                    -100, 100
                )
                estimate = np.abs(y @ basis(n, f)) * 2 / n
                np.testing.assert_allclose(estimate, height, atol=1e-10)

    def test_noninteger_dc_leakage(self):
        n = 50
        f = (9.0, 18.0)
        constant = np.full(n, 10.0)
        leaked = constant @ np.exp(2j * np.pi * np.outer(np.arange(n) / 250, f))
        self.assertTrue(np.all(np.abs(leaked) * 2 / n > 1.5))
        np.testing.assert_allclose(constant @ basis(n, f), 0, atol=1e-10)

    def test_ill_conditioned_rejected(self):
        with self.assertRaises(ValueError):
            basis(50, (10, 10))


if __name__ == "__main__":
    unittest.main()
