using System.Collections.Generic;
using NX10.Contracts;

namespace NX10.Internal.Capture
{
    /// <summary>
    /// Coordinates per-sensor <see cref="SensorBlockBuilder"/> instances for Accelerometer,
    /// Gyroscope, Gravity, and Magnetometer plus window <see cref="GapRecord"/> tracking.
    /// Exposes <see cref="BoundedMotionSampleCount"/> excluding Magnetometer per W0-10.
    /// </summary>
    public sealed class MotionWindowAggregator : IMotionSampleConsumer
    {
        private readonly SensorBlockBuilder _accelerometer = new SensorBlockBuilder(Sensor.Accelerometer);
        private readonly SensorBlockBuilder _gyroscope = new SensorBlockBuilder(Sensor.Gyroscope);
        private readonly SensorBlockBuilder _gravity = new SensorBlockBuilder(Sensor.Gravity);
        private readonly SensorBlockBuilder _magnetometer = new SensorBlockBuilder(Sensor.Magnetometer);

        private readonly List<GapRecord> _windowGaps = new List<GapRecord>(16);

        private bool _accelerometerEnabled;
        private bool _gyroscopeEnabled;
        private bool _gravityEnabled;
        private bool _magnetometerEnabled;

        private bool _hasLastAcc;
        private RawMotionSample _lastAcc;
        private long _sessionAccSamples;

        private bool _hasLastGyro;
        private RawMotionSample _lastGyro;
        private long _sessionGyroSamples;

        private bool _hasLastGrav;
        private RawMotionSample _lastGrav;
        private long _sessionGravSamples;

        private bool _hasLastMag;
        private RawMotionSample _lastMag;
        private long _sessionMagSamples;

        public MotionWindowAggregator()
        {
            Configure(SessionSettings.CreateDefaults());
        }

        /// <summary>
        /// W8-26 bounded motion sample count (Accelerometer + Gyroscope + Gravity ONLY;
        /// explicitly excludes Magnetometer per W0-10 / BUILDING_AN_SDK.md).
        /// </summary>
        public int BoundedMotionSampleCount
        {
            get
            {
                return _accelerometer.WindowSampleCount
                    + _gyroscope.WindowSampleCount
                    + _gravity.WindowSampleCount;
            }
        }

        public int TotalMotionSampleCount
        {
            get { return BoundedMotionSampleCount + _magnetometer.WindowSampleCount; }
        }

        public int GapCount
        {
            get { return _windowGaps.Count; }
        }

        public void Configure(
            SessionSettings settings,
            double accelerometerScale = SampleQuantizer.AccelerometerScale,
            double gyroscopeScale = SampleQuantizer.GyroscopeScale,
            double gravityScale = SampleQuantizer.GravityScale,
            double magnetometerScale = SampleQuantizer.MagnetometerScale)
        {
            SessionSettings s = settings ?? SessionSettings.CreateDefaults();

            _accelerometerEnabled = s.AccelerometerHz > 0u;
            _gyroscopeEnabled = s.GyroscopeHz > 0u;
            _gravityEnabled = s.GravityHz > 0u;
            _magnetometerEnabled = s.MagnetometerHz > 0u;

            _accelerometer.Configure(
                accelerometerScale,
                s.AccelerometerHz,
                s.AccelerometerHoldTolerance,
                s.HoldRunLength,
                s.GapThresholdMs,
                s.GapThresholdPeriods);

            _gyroscope.Configure(
                gyroscopeScale,
                s.GyroscopeHz,
                s.GyroscopeHoldTolerance,
                s.HoldRunLength,
                s.GapThresholdMs,
                s.GapThresholdPeriods);

            _gravity.Configure(
                gravityScale,
                s.GravityHz,
                s.GravityHoldTolerance,
                s.HoldRunLength,
                s.GapThresholdMs,
                s.GapThresholdPeriods);

            _magnetometer.Configure(
                magnetometerScale,
                s.MagnetometerHz,
                s.MagnetometerHoldTolerance,
                s.HoldRunLength,
                s.GapThresholdMs,
                s.GapThresholdPeriods);
        }

        public void OnMotionSample(in RawMotionSample sample)
        {
            switch (sample.Sensor)
            {
                case Sensor.Accelerometer:
                    if (_accelerometerEnabled)
                    {
                        _accelerometer.AddSample(in sample, _windowGaps);
                        _hasLastAcc = true;
                        _lastAcc = sample;
                        _sessionAccSamples++;
                    }
                    break;

                case Sensor.Gyroscope:
                    if (_gyroscopeEnabled)
                    {
                        _gyroscope.AddSample(in sample, _windowGaps);
                        _hasLastGyro = true;
                        _lastGyro = sample;
                        _sessionGyroSamples++;
                    }
                    break;

                case Sensor.Gravity:
                    if (_gravityEnabled)
                    {
                        _gravity.AddSample(in sample, _windowGaps);
                        _hasLastGrav = true;
                        _lastGrav = sample;
                        _sessionGravSamples++;
                    }
                    break;

                case Sensor.Magnetometer:
                    if (_magnetometerEnabled)
                    {
                        _magnetometer.AddSample(in sample, _windowGaps);
                        _hasLastMag = true;
                        _lastMag = sample;
                        _sessionMagSamples++;
                    }
                    break;
            }
        }

        public void RecordExternalGap(GapRecord gap)
        {
            _windowGaps.Add(gap);
        }

        public void FlushWindowTo(List<SensorBlock> blocksTarget, List<GapRecord> gapsTarget)
        {
            _accelerometer.FlushTo(blocksTarget);
            _gyroscope.FlushTo(blocksTarget);
            _gravity.FlushTo(blocksTarget);
            _magnetometer.FlushTo(blocksTarget);

            if (gapsTarget != null)
            {
                for (int i = 0; i < _windowGaps.Count; i++)
                {
                    gapsTarget.Add(_windowGaps[i]);
                }
            }

            _windowGaps.Clear();
        }

        public void ResetWindow()
        {
            _accelerometer.ResetWindow();
            _gyroscope.ResetWindow();
            _gravity.ResetWindow();
            _magnetometer.ResetWindow();
            _windowGaps.Clear();
        }

        public void ResetSession()
        {
            ResetWindow();

            _hasLastAcc = false;
            _lastAcc = default;
            _sessionAccSamples = 0L;

            _hasLastGyro = false;
            _lastGyro = default;
            _sessionGyroSamples = 0L;

            _hasLastGrav = false;
            _lastGrav = default;
            _sessionGravSamples = 0L;

            _hasLastMag = false;
            _lastMag = default;
            _sessionMagSamples = 0L;
        }

        public NX10MotionChannelReading GetChannelReading(Sensor sensor)
        {
            switch (sensor)
            {
                case Sensor.Accelerometer:
                    return new NX10MotionChannelReading(
                        _hasLastAcc,
                        Sensor.Accelerometer,
                        _lastAcc.Source,
                        _lastAcc.FallbackReason,
                        _lastAcc.Unit,
                        _lastAcc.X,
                        _lastAcc.Y,
                        _lastAcc.Z,
                        _accelerometer.WindowSampleCount,
                        _sessionAccSamples);

                case Sensor.Gyroscope:
                    return new NX10MotionChannelReading(
                        _hasLastGyro,
                        Sensor.Gyroscope,
                        _lastGyro.Source,
                        _lastGyro.FallbackReason,
                        _lastGyro.Unit,
                        _lastGyro.X,
                        _lastGyro.Y,
                        _lastGyro.Z,
                        _gyroscope.WindowSampleCount,
                        _sessionGyroSamples);

                case Sensor.Gravity:
                    return new NX10MotionChannelReading(
                        _hasLastGrav,
                        Sensor.Gravity,
                        _lastGrav.Source,
                        _lastGrav.FallbackReason,
                        _lastGrav.Unit,
                        _lastGrav.X,
                        _lastGrav.Y,
                        _lastGrav.Z,
                        _gravity.WindowSampleCount,
                        _sessionGravSamples);

                case Sensor.Magnetometer:
                    return new NX10MotionChannelReading(
                        _hasLastMag,
                        Sensor.Magnetometer,
                        _lastMag.Source,
                        _lastMag.FallbackReason,
                        _lastMag.Unit,
                        _lastMag.X,
                        _lastMag.Y,
                        _lastMag.Z,
                        _magnetometer.WindowSampleCount,
                        _sessionMagSamples);

                default:
                    return new NX10MotionChannelReading(
                        false,
                        sensor,
                        CaptureSource.Unspecified,
                        FallbackReason.Unspecified,
                        ValueUnit.Unspecified,
                        0f,
                        0f,
                        0f,
                        0,
                        0L);
            }
        }

        public void RecycleBlocks(List<SensorBlock> blocks)
        {
            if (blocks == null)
            {
                return;
            }

            for (int i = 0; i < blocks.Count; i++)
            {
                SensorBlock block = blocks[i];
                if (block == null)
                {
                    continue;
                }

                switch (block.Sensor)
                {
                    case Sensor.Accelerometer:
                        _accelerometer.RecycleBlock(block);
                        break;
                    case Sensor.Gyroscope:
                        _gyroscope.RecycleBlock(block);
                        break;
                    case Sensor.Gravity:
                        _gravity.RecycleBlock(block);
                        break;
                    case Sensor.Magnetometer:
                        _magnetometer.RecycleBlock(block);
                        break;
                    default:
                        block.Clear();
                        break;
                }
            }

            blocks.Clear();
        }
    }
}
