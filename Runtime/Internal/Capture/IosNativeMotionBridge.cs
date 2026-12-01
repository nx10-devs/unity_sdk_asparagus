using NX10.Contracts;
#if UNITY_IOS && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

namespace NX10.Internal.Capture
{
    /// <summary>
    /// Zero-allocation P/Invoke iOS native sensor bridge and system-state provider backed by
    /// <c>NX10SensorPlugin.mm</c>.
    /// </summary>
    public sealed class IosNativeMotionBridge : INativeMotionBridge, ISystemStateProvider
    {
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal", EntryPoint = "nx10_sensor_is_available")]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool Nx10SensorIsAvailable();

        [DllImport("__Internal", EntryPoint = "nx10_sensor_has_sensor")]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool Nx10SensorHasSensor(int sensorId);

        [DllImport("__Internal", EntryPoint = "nx10_sensor_start")]
        private static extern int Nx10SensorStart(int sensorId, int requestedHz, int bufferSeconds);

        [DllImport("__Internal", EntryPoint = "nx10_sensor_stop")]
        private static extern void Nx10SensorStop(int sensorId);

        [DllImport("__Internal", EntryPoint = "nx10_sensor_stop_all")]
        private static extern void Nx10SensorStopAll();

        [DllImport("__Internal", EntryPoint = "nx10_sensor_set_unity_paused")]
        private static extern void Nx10SensorSetUnityPaused(
            [MarshalAs(UnmanagedType.I1)] bool paused,
            int bufferSeconds);

        [DllImport("__Internal", EntryPoint = "nx10_sensor_get_clock_us")]
        private static extern long Nx10SensorGetClockUs();

        [DllImport("__Internal", EntryPoint = "nx10_sensor_drain")]
        private static extern int Nx10SensorDrain(long[] outPackedBuffer, int maxSamples);

        [DllImport("__Internal", EntryPoint = "nx10_sensor_consume_overflow")]
        [return: MarshalAs(UnmanagedType.I1)]
        private static extern bool Nx10SensorConsumeOverflow(int sensorId, out long outStartUs, out long outEndUs);

        [DllImport("__Internal", EntryPoint = "nx10_sensor_consume_error_count")]
        private static extern int Nx10SensorConsumeErrorCount();

        [DllImport("__Internal", EntryPoint = "nx10_sensor_get_screen_brightness")]
        private static extern float Nx10SensorGetScreenBrightness();

        [DllImport("__Internal", EntryPoint = "nx10_sensor_is_screen_locked")]
        private static extern int Nx10SensorIsScreenLocked();
#endif

        public CaptureSource SourceKind
        {
            get { return CaptureSource.NativeIos; }
        }

        public Platform NativePlatform
        {
            get { return Platform.Ios; }
        }

        public bool IsPluginAvailable
        {
            get
            {
#if UNITY_IOS && !UNITY_EDITOR
                try
                {
                    return Nx10SensorIsAvailable();
                }
                catch
                {
                    return false;
                }
#else
                return false;
#endif
            }
        }

        public ValueUnit GetSensorUnit(Sensor sensor)
        {
            switch (sensor)
            {
                case Sensor.Accelerometer: return ValueUnit.G;
                case Sensor.Gyroscope: return ValueUnit.RadiansPerSecond;
                case Sensor.Gravity: return ValueUnit.G;
                case Sensor.Magnetometer: return ValueUnit.Microtesla;
                default: return ValueUnit.Unspecified;
            }
        }

        public bool HasSensor(Sensor sensor)
        {
#if UNITY_IOS && !UNITY_EDITOR
            try
            {
                return Nx10SensorHasSensor((int)sensor);
            }
            catch
            {
                return false;
            }
#else
            return false;
#endif
        }

        public NativeSensorStartResult StartSensor(Sensor sensor, uint requestedHz, uint bufferSeconds)
        {
#if UNITY_IOS && !UNITY_EDITOR
            try
            {
                int hz = requestedHz > int.MaxValue ? int.MaxValue : (int)requestedHz;
                int bufS = bufferSeconds > int.MaxValue ? int.MaxValue : (int)bufferSeconds;
                int status = Nx10SensorStart((int)sensor, hz, bufS);
                if (status == 1) return NativeSensorStartResult.Started;
                if (status == 0) return NativeSensorStartResult.MissingOrRefused;
                return NativeSensorStartResult.Error;
            }
            catch
            {
                return NativeSensorStartResult.Error;
            }
#else
            return NativeSensorStartResult.Error;
#endif
        }

        public void StopSensor(Sensor sensor)
        {
#if UNITY_IOS && !UNITY_EDITOR
            try
            {
                Nx10SensorStop((int)sensor);
            }
            catch
            {
            }
#endif
        }

        public void StopAll()
        {
#if UNITY_IOS && !UNITY_EDITOR
            try
            {
                Nx10SensorStopAll();
            }
            catch
            {
            }
#endif
        }

        public void SetUnityPaused(bool paused, uint bufferSeconds)
        {
#if UNITY_IOS && !UNITY_EDITOR
            try
            {
                int bufS = bufferSeconds > int.MaxValue ? int.MaxValue : (int)bufferSeconds;
                Nx10SensorSetUnityPaused(paused, bufS);
            }
            catch
            {
            }
#endif
        }

        public bool TryGetSensorClockUs(out long sensorTimeUs)
        {
#if UNITY_IOS && !UNITY_EDITOR
            try
            {
                sensorTimeUs = Nx10SensorGetClockUs();
                return true;
            }
            catch
            {
                sensorTimeUs = 0L;
                return false;
            }
#else
            sensorTimeUs = 0L;
            return false;
#endif
        }

        public int DrainPackedSamples(long[] destinationPacked, int maxSamples)
        {
#if UNITY_IOS && !UNITY_EDITOR
            if (destinationPacked == null || maxSamples <= 0)
            {
                return 0;
            }

            int capSamples = destinationPacked.Length / PackedMotionRecord.LongsPerSample;
            if (capSamples <= 0)
            {
                return 0;
            }

            int limit = maxSamples < capSamples ? maxSamples : capSamples;
            try
            {
                return Nx10SensorDrain(destinationPacked, limit);
            }
            catch
            {
                return -1;
            }
#else
            return 0;
#endif
        }

        public bool TryConsumeOverflow(Sensor sensor, out long startTimeUs, out long endTimeUs)
        {
#if UNITY_IOS && !UNITY_EDITOR
            try
            {
                return Nx10SensorConsumeOverflow((int)sensor, out startTimeUs, out endTimeUs);
            }
            catch
            {
                startTimeUs = 0L;
                endTimeUs = 0L;
                return false;
            }
#else
            startTimeUs = 0L;
            endTimeUs = 0L;
            return false;
#endif
        }

        public int ConsumeErrorCount()
        {
#if UNITY_IOS && !UNITY_EDITOR
            try
            {
                int count = Nx10SensorConsumeErrorCount();
                return count > 0 ? count : 0;
            }
            catch
            {
                return 1;
            }
#else
            return 0;
#endif
        }

        public bool TryGetScreenBrightness(out double brightness01)
        {
#if UNITY_IOS && !UNITY_EDITOR
            try
            {
                float b = Nx10SensorGetScreenBrightness();
                if (float.IsNaN(b) || float.IsInfinity(b) || b < 0f)
                {
                    brightness01 = 0d;
                    return false;
                }

                brightness01 = b > 1f ? 1d : (double)b;
                return true;
            }
            catch
            {
                brightness01 = 0d;
                return false;
            }
#else
            brightness01 = 0d;
            return false;
#endif
        }

        public bool TryGetScreenLocked(out bool isLocked)
        {
#if UNITY_IOS && !UNITY_EDITOR
            try
            {
                int state = Nx10SensorIsScreenLocked();
                if (state < 0)
                {
                    isLocked = false;
                    return false;
                }

                isLocked = state != 0;
                return true;
            }
            catch
            {
                isLocked = false;
                return false;
            }
#else
            isLocked = false;
            return false;
#endif
        }
    }
}
