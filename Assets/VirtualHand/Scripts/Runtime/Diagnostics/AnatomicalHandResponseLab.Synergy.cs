using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Neuralife.VirtualHand.Control.Synergy;
using UnityEngine;

namespace Neuralife.VirtualHand.Diagnostics
{
    public sealed partial class AnatomicalHandResponseLab
    {
        const float ManualSynergyCoefficientLimit = 3f;
        const string ManualSynergyBasisResource = "Control/H15SyntheticBasis";

        sealed class ManualSynergyInput
        {
            public int Rank;
            public bool IsSynthetic;
            public string BasisSha256;
            public float[] Coefficients;

            public ManualSynergyInput Copy()
            {
                return new ManualSynergyInput
                {
                    Rank = Rank,
                    IsSynthetic = IsSynthetic,
                    BasisSha256 = BasisSha256,
                    Coefficients = (float[])Coefficients.Clone(),
                };
            }
        }

        int _controlViewIndex;
        HandSynergyBasis _manualSynergyBasis;
        HandSynergyDecoder _manualSynergyDecoder;
        string _manualSynergyBasisSha256 = string.Empty;
        readonly float[][] _manualSynergyCoefficients = { new float[4], new float[4] };
        readonly string[,] _manualSynergyCoefficientText = new string[2, 4];
        readonly bool[] _manualSynergyCoefficientsInitialized = new bool[2];
        readonly ManualSynergyInput[] _manualSynergyInput = new ManualSynergyInput[2];
        readonly ManualSynergyInput[] _acceptedManualSynergyInput = new ManualSynergyInput[2];
        readonly ManualSynergyInput[] _savedManualSynergyInput = new ManualSynergyInput[2];
        readonly string[] _controlModeProvenance = { "MANUAL_JOINT", "MANUAL_JOINT" };
        readonly string[] _acceptedControlModeProvenance = { "UNKNOWN", "UNKNOWN" };
        readonly string[] _savedControlModeProvenance = { "UNKNOWN", "UNKNOWN" };

        /// <summary>
        /// Atomically drafts a full 20-control frame on the existing MANUAL
        /// grant. No transform is written here; Update submits the frame to
        /// the existing Host/Router chain.
        /// </summary>
        public bool TrySetControlFrame(SeatedHandSide side, IReadOnlyList<float> normalizedControls)
        {
            if (!TrySideIndex(side, out int sideIndex))
                return Fail("Control frame requires the Left or Right hand.");
            if (!_ready)
                return Fail("Control frame refused: the anatomical hand lab is not ready.");
            if (normalizedControls == null || normalizedControls.Count != ControlChannelCount)
                return Fail("Control frame must contain exactly 20 normalized values.");

            var candidate = new float[ControlChannelCount];
            for (int channel = 0; channel < candidate.Length; channel++)
            {
                float value = normalizedControls[channel];
                if (!IsFinite(value) || value < 0f || value > 1f)
                    return Fail("Control frame channel " + channel + " must be finite and normalized to [0, 1].");
                candidate[channel] = value;
            }

            Array.Copy(candidate, _controls[sideIndex], ControlChannelCount);
            for (int channel = 0; channel < ControlChannelCount; channel++)
                _controlText[sideIndex, channel] = candidate[channel].ToString("0.###", CultureInfo.InvariantCulture);
            _controlsDirty[sideIndex] = true;
            MarkManualJointEdit(sideIndex);
            _status = "Draft MANUAL joint frame for " + side + "; Host admission is pending.";
            return true;
        }

        /// <summary>
        /// Decode human-entered synergy coefficients, then draft the resulting
        /// 20-control pose as MANUAL. This deliberately does not call
        /// VirtualHandHost.TrySubmitIntent or the inference provider: values
        /// entered in this lab are manual software controls, not predictions.
        /// </summary>
        public bool TryApplyManualSynergyCoefficients(
            SeatedHandSide side, IReadOnlyList<float> coefficients)
        {
            if (!TrySideIndex(side, out int sideIndex))
                return Fail("Synergy input requires the Left or Right hand.");
            if (!_ready)
                return Fail("Synergy input refused: the anatomical hand lab is not ready.");
            if (!TryEnsureManualSynergyDecoder())
                return false;
            if (!TryDecodeManualSynergy(coefficients, out float[] controls, out string error))
                return Fail(error);

            if (!TrySetControlFrame(side, controls))
                return false;

            var acceptedIntent = new ManualSynergyInput
            {
                Rank = _manualSynergyBasis.Rank,
                IsSynthetic = _manualSynergyBasis.IsSynthetic,
                BasisSha256 = _manualSynergyBasisSha256,
                Coefficients = CopyCoefficients(coefficients),
            };
            _manualSynergyInput[sideIndex] = acceptedIntent;
            _controlModeProvenance[sideIndex] = "MANUAL_SYNERGY";
            _status = "Draft MANUAL_SYNERGY for " + side + "; coefficients are software input. " +
                      (_manualSynergyBasis.IsSynthetic ? "Basis is SYNTHETIC." : "Basis is frozen data.");
            return true;
        }

        void OnManualFrameAccepted(int sideIndex)
        {
            if (sideIndex < 0 || sideIndex >= _acceptedManualSynergyInput.Length)
                return;
            _acceptedManualSynergyInput[sideIndex] = _manualSynergyInput[sideIndex]?.Copy();
            _acceptedControlModeProvenance[sideIndex] = _controlModeProvenance[sideIndex];
        }

        void ResetAcceptedManualInput()
        {
            for (int sideIndex = 0; sideIndex < _acceptedManualSynergyInput.Length; sideIndex++)
            {
                _acceptedManualSynergyInput[sideIndex] = null;
                _acceptedControlModeProvenance[sideIndex] = "UNKNOWN";
            }
        }

        void SaveAcceptedManualInput(int sideIndex)
        {
            if (sideIndex < 0 || sideIndex >= _acceptedManualSynergyInput.Length)
                return;
            _savedManualSynergyInput[sideIndex] = _acceptedManualSynergyInput[sideIndex]?.Copy();
            _savedControlModeProvenance[sideIndex] = _acceptedControlModeProvenance[sideIndex];
        }

        void RestoreSavedManualInput(int sideIndex)
        {
            if (sideIndex < 0 || sideIndex >= _manualSynergyInput.Length)
                return;
            _manualSynergyInput[sideIndex] = _savedManualSynergyInput[sideIndex]?.Copy();
            _controlModeProvenance[sideIndex] = string.IsNullOrEmpty(_savedControlModeProvenance[sideIndex]) ||
                                                 _savedControlModeProvenance[sideIndex] == "UNKNOWN"
                ? "MANUAL_JOINT" : _savedControlModeProvenance[sideIndex];
        }

        void MarkManualJointEdit(int sideIndex)
        {
            if (sideIndex < 0 || sideIndex >= _manualSynergyInput.Length)
                return;
            _manualSynergyInput[sideIndex] = null;
            _controlModeProvenance[sideIndex] = "MANUAL_JOINT";
        }

        bool TryEnsureManualSynergyDecoder()
        {
            if (_manualSynergyDecoder != null)
                return true;

            TextAsset basisAsset = Resources.Load<TextAsset>(ManualSynergyBasisResource);
            if (basisAsset == null)
                return Fail("Frozen synergy basis is missing at Resources/" + ManualSynergyBasisResource + ".json.");

            try
            {
                HandSynergyBasis basis = HandSynergyBasis.Load(basisAsset);
                if (basis.Rank != _manualSynergyCoefficients[0].Length)
                    return Fail("The frozen synergy basis rank does not match this lab's coefficient controls.");
                _manualSynergyBasis = basis;
                _manualSynergyDecoder = new HandSynergyDecoder(basis);
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] digest = sha.ComputeHash(Encoding.UTF8.GetBytes(basisAsset.text));
                    var hex = new StringBuilder(digest.Length * 2);
                    for (int i = 0; i < digest.Length; i++)
                        hex.Append(digest[i].ToString("X2", CultureInfo.InvariantCulture));
                    _manualSynergyBasisSha256 = hex.ToString();
                }
                return true;
            }
            catch (Exception ex)
            {
                _manualSynergyBasis = null;
                _manualSynergyDecoder = null;
                _manualSynergyBasisSha256 = string.Empty;
                return Fail("Frozen synergy basis was rejected: " + ex.Message);
            }
        }

        bool TryDecodeManualSynergy(
            IReadOnlyList<float> coefficients, out float[] controls, out string error)
        {
            controls = null;
            error = string.Empty;
            if (_manualSynergyBasis == null || _manualSynergyDecoder == null)
            {
                error = "A valid frozen synergy basis must be loaded before decoding.";
                return false;
            }
            if (coefficients == null || coefficients.Count != _manualSynergyBasis.Rank)
            {
                error = "Synergy input must contain exactly " + _manualSynergyBasis.Rank + " finite coefficients.";
                return false;
            }

            var intent = new float[coefficients.Count];
            for (int i = 0; i < intent.Length; i++)
            {
                float value = coefficients[i];
                if (!IsFinite(value) || value < -ManualSynergyCoefficientLimit ||
                    value > ManualSynergyCoefficientLimit)
                {
                    error = "Synergy coefficient " + i + " must be finite and inside [-" +
                            ManualSynergyCoefficientLimit.ToString("0.#", CultureInfo.InvariantCulture) + ", +" +
                            ManualSynergyCoefficientLimit.ToString("0.#", CultureInfo.InvariantCulture) + "].";
                    return false;
                }
                intent[i] = value;
            }

            try
            {
                // Zero assistance keeps this manual path independent from both
                // the model-prediction lane and the assistance lane.
                HandSynergyDecodeResult decoded = _manualSynergyDecoder.Decode(intent, null, 0f);
                controls = Copy(decoded.FinalOutput);
                return true;
            }
            catch (Exception ex)
            {
                error = "Synergy decode refused: " + ex.Message;
                return false;
            }
        }

        float[] CopyCoefficients(IReadOnlyList<float> coefficients)
        {
            var copy = new float[coefficients.Count];
            for (int i = 0; i < copy.Length; i++)
                copy[i] = coefficients[i];
            return copy;
        }

        void SelectControlView(int viewIndex, int sideIndex)
        {
            _controlViewIndex = Mathf.Clamp(viewIndex, 0, 1);
            if (_controlViewIndex == 1 && !_manualSynergyCoefficientsInitialized[sideIndex])
                TrySyncManualSynergyFromJointDraft(sideIndex);
        }

        bool TrySyncManualSynergyFromJointDraft(int sideIndex)
        {
            if (!TryEnsureManualSynergyDecoder())
                return false;
            try
            {
                float[] encoded = _manualSynergyBasis.Encode(_controls[sideIndex]);
                for (int i = 0; i < encoded.Length; i++)
                    if (!IsFinite(encoded[i]) || encoded[i] < -ManualSynergyCoefficientLimit ||
                        encoded[i] > ManualSynergyCoefficientLimit)
                        return Fail("Current joint draft encodes outside the manual coefficient UI range; pose was preserved.");

                Array.Copy(encoded, _manualSynergyCoefficients[sideIndex], encoded.Length);
                for (int i = 0; i < encoded.Length; i++)
                    _manualSynergyCoefficientText[sideIndex, i] = encoded[i].ToString("0.###", CultureInfo.InvariantCulture);
                _manualSynergyCoefficientsInitialized[sideIndex] = true;
                return true;
            }
            catch (Exception ex)
            {
                return Fail("Current joint pose could not be projected into the synergy basis: " + ex.Message);
            }
        }

        bool TrySetManualSynergyDraft(int sideIndex, int component, float value)
        {
            if (component < 0 || component >= _manualSynergyCoefficients[sideIndex].Length ||
                !IsFinite(value) || value < -ManualSynergyCoefficientLimit || value > ManualSynergyCoefficientLimit)
                return Fail("Manual synergy coefficients must be finite and inside the displayed software range.");
            _manualSynergyCoefficients[sideIndex][component] = value;
            _manualSynergyCoefficientText[sideIndex, component] = value.ToString("0.###", CultureInfo.InvariantCulture);
            return true;
        }

        void DrawManualSynergyControls(int sideIndex)
        {
            if (!TryEnsureManualSynergyDecoder())
            {
                GUILayout.Label(_status, GUI.skin.box);
                return;
            }
            if (!_manualSynergyCoefficientsInitialized[sideIndex])
                TrySyncManualSynergyFromJointDraft(sideIndex);

            GUILayout.Label("Manual low-dimensional coefficients produce a MANUAL software pose.");
            GUILayout.Label("No model prediction is generated here; model input remains on the existing Host inference provider.");
            GUILayout.Label("Basis: rank " + _manualSynergyBasis.Rank + ", samples " + _manualSynergyBasis.SampleCount +
                            ", " + (_manualSynergyBasis.IsSynthetic ? "SYNTHETIC" : "frozen non-synthetic basis"));
            GUILayout.Label("Each coefficient range [-3, +3] is a software UI bound, not a clinical range.");

            for (int component = 0; component < _manualSynergyBasis.Rank; component++)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("Synergy " + (component + 1).ToString(CultureInfo.InvariantCulture), GUILayout.Width(110f));
                float current = _manualSynergyCoefficients[sideIndex][component];
                float slider = GUILayout.HorizontalSlider(current, -ManualSynergyCoefficientLimit,
                    ManualSynergyCoefficientLimit, GUILayout.Width(200f));
                if (!Mathf.Approximately(slider, current))
                    TrySetManualSynergyDraft(sideIndex, component, slider);

                string edited = GUILayout.TextField(_manualSynergyCoefficientText[sideIndex, component],
                    12, GUILayout.Width(72f));
                if (!string.Equals(edited, _manualSynergyCoefficientText[sideIndex, component], StringComparison.Ordinal))
                {
                    _manualSynergyCoefficientText[sideIndex, component] = edited;
                    if (float.TryParse(edited, NumberStyles.Float, CultureInfo.InvariantCulture, out float value))
                        TrySetManualSynergyDraft(sideIndex, component, value);
                }
                GUILayout.EndHorizontal();
            }

            if (TryDecodeManualSynergy(_manualSynergyCoefficients[sideIndex], out float[] preview, out string error))
            {
                double squaredError = 0d;
                for (int i = 0; i < preview.Length; i++)
                {
                    double delta = preview[i] - _controls[sideIndex][i];
                    squaredError += delta * delta;
                }
                GUILayout.Label("Preview RMSE vs current draft: " +
                    Math.Sqrt(squaredError / preview.Length).ToString("0.0000", CultureInfo.InvariantCulture) +
                    " (software projection residual; not a tracking error)");
                for (int i = 0; i < preview.Length; i++)
                    GUILayout.Label(HandJointLab.ControlLabels[i] + ": " + preview[i].ToString("0.000", CultureInfo.InvariantCulture));
            }
            else
            {
                GUILayout.Label(error, GUI.skin.box);
            }

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Sync coefficients from joint draft"))
                TrySyncManualSynergyFromJointDraft(sideIndex);
            if (GUILayout.Button("Apply as MANUAL pose") &&
                TryApplyManualSynergyCoefficients(
                    sideIndex == 0 ? SeatedHandSide.Left : SeatedHandSide.Right,
                    _manualSynergyCoefficients[sideIndex]))
                _manualSynergyCoefficientsInitialized[sideIndex] = true;
            GUILayout.EndHorizontal();
            GUILayout.Label("Mode switches and coefficient edits do not move the hand until Apply. The admitted frame keeps the current wrist pose.");
        }
    }
}
