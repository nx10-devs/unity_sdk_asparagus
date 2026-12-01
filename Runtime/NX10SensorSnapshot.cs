using NX10.Contracts;
using NX10.Internal.Capture;

namespace NX10
{
    /// <summary>
    /// Zero-allocation read-only snapshot of the latest SDK-ingested motion sample and sample counts
    /// for a single sensor channel (Accelerometer, Gyroscope, Gravity, or Magnetometer).
    /// </summary>
    public readonly struct NX10MotionChannelReading
    {
        public readonly bool HasSample;
        public readonly Sensor Sensor;
        public readonly CaptureSource Source;
        public readonly FallbackReason FallbackReason;
        public readonly ValueUnit Unit;
        public readonly float X;
        public readonly float Y;
        public readonly float Z;
        public readonly int WindowSamples;
        public readonly long SessionSamples;

        public NX10MotionChannelReading(
            bool hasSample,
            Sensor sensor,
            CaptureSource source,
            FallbackReason fallbackReason,
            ValueUnit unit,
            float x,
            float y,
            float z,
            int windowSamples,
            long sessionSamples)
        {
            HasSample = hasSample;
            Sensor = sensor;
            Source = source;
            FallbackReason = fallbackReason;
            Unit = unit;
            X = x;
            Y = y;
            Z = z;
            WindowSamples = windowSamples;
            SessionSamples = sessionSamples;
        }
    }

    /// <summary>
    /// Zero-allocation read-only snapshot of the latest SDK-ingested touch sample and touch counts.
    /// </summary>
    public readonly struct NX10TouchReading
    {
        public readonly bool HasSample;
        public readonly TouchMode Mode;
        public readonly uint FingerId;
        public readonly TouchPhaseKind Phase;
        public readonly float X;
        public readonly float Y;
        public readonly float SizeMajor;
        public readonly float SizeMinor;
        public readonly float Pressure;
        public readonly bool HasPressure;
        public readonly int WindowContacts;
        public readonly int WindowSamples;
        public readonly long SessionSamples;

        public NX10TouchReading(
            bool hasSample,
            TouchMode mode,
            uint fingerId,
            TouchPhaseKind phase,
            float x,
            float y,
            float sizeMajor,
            float sizeMinor,
            float pressure,
            bool hasPressure,
            int windowContacts,
            int windowSamples,
            long sessionSamples)
        {
            HasSample = hasSample;
            Mode = mode;
            FingerId = fingerId;
            Phase = phase;
            X = x;
            Y = y;
            SizeMajor = sizeMajor;
            SizeMinor = sizeMinor;
            Pressure = pressure;
            HasPressure = hasPressure;
            WindowContacts = windowContacts;
            WindowSamples = windowSamples;
            SessionSamples = sessionSamples;
        }
    }

    /// <summary>
    /// Zero-allocation read-only snapshot of the exact latest sensor/touch samples ingested into
    /// <see cref="NX10SDK"/>'s batch builders plus session closed-batch and <c>2xx</c> upload counters.
    /// </summary>
    public readonly struct NX10SensorSnapshot
    {
        public readonly NX10MotionChannelReading Accelerometer;
        public readonly NX10MotionChannelReading Gyroscope;
        public readonly NX10MotionChannelReading Gravity;
        public readonly NX10MotionChannelReading Magnetometer;
        public readonly NX10TouchReading Touch;
        public readonly uint SessionClosedBatches;
        public readonly uint SessionClosedSensorBlocks;
        public readonly uint SessionClosedTouchBatches;
        public readonly uint TotalUploadedBatches2xx;
        public readonly long LastUploadStatusCode;

        public NX10SensorSnapshot(
            NX10MotionChannelReading accelerometer,
            NX10MotionChannelReading gyroscope,
            NX10MotionChannelReading gravity,
            NX10MotionChannelReading magnetometer,
            NX10TouchReading touch,
            uint sessionClosedBatches,
            uint sessionClosedSensorBlocks,
            uint sessionClosedTouchBatches,
            uint totalUploadedBatches2xx,
            long lastUploadStatusCode)
        {
            Accelerometer = accelerometer;
            Gyroscope = gyroscope;
            Gravity = gravity;
            Magnetometer = magnetometer;
            Touch = touch;
            SessionClosedBatches = sessionClosedBatches;
            SessionClosedSensorBlocks = sessionClosedSensorBlocks;
            SessionClosedTouchBatches = sessionClosedTouchBatches;
            TotalUploadedBatches2xx = totalUploadedBatches2xx;
            LastUploadStatusCode = lastUploadStatusCode;
        }
    }
}
