namespace DualSenseStudio.App.Services;

public enum GyroState { Off, NoSensor, Waiting, Active, Calibrating }

/// <summary>
/// Gyro aiming for games that only read sticks: the controller's rotation speed becomes extra right
/// stick deflection (speed to speed, so the camera turns while the controller turns). Follows the
/// GyroWiki practice: player-space yaw so turning follows the room rather than how the pad is
/// tilted, a tightening threshold that swallows sensor noise, smoothing only for tiny motions,
/// bias correction whenever the controller rests, and an anti-deadzone so slow aiming is not eaten
/// by the game's own stick deadzone.
/// </summary>
public sealed class GyroAim
{
    public const double FullScaleDps = 180;          // rotation speed for full deflection at 100 % sensitivity
    private const double RadToDeg = 180 / Math.PI;
    private const double TightenDps = 1.5, GateDps = .25, SmoothDps = 6, StillDps = 2.5, StillSeconds = 1;
    private const double CalibrationSeconds = 1.5, CalibrationSpreadDps = 3, MaxBiasDps = 10;
    private const double YawRelax = 1.41;              // GyroWiki player-space yaw

    public double Sensitivity { get; set; } = 1;
    public double AntiDeadzone { get; set; } = .15;
    public bool InvertY { get; set; }
    public bool Calibrating => _calibrateLeft > 0;

    private Vector3 _bias, _gravity = new(0, 1, 0), _sum, _min, _max;
    private double _smoothYaw, _smoothPitch, _still, _calibrateLeft;
    private bool _hasGravity;
    private int _samples, _calibrationResult;

    /// <summary>Starts a 1.5 s measurement of the resting bias; the controller must lie still.</summary>
    public void BeginCalibration()
    {
        _calibrateLeft = CalibrationSeconds;
        _sum = new(0, 0, 0); _min = new(double.MaxValue, double.MaxValue, double.MaxValue); _max = new(double.MinValue, double.MinValue, double.MinValue);
        _samples = 0;
    }

    /// <summary>1 after a successful calibration, -1 when the controller moved, 0 otherwise; reading clears it.</summary>
    public int TakeCalibrationResult() => Interlocked.Exchange(ref _calibrationResult, 0);

    /// <summary>
    /// gyro: rad/s around x (pitch), y (yaw), z (roll) as SDL reports them; accel: m/s² with gravity,
    /// or empty. Returns the stick deflection to add to the right stick (XInput sense: +Y is up).
    /// </summary>
    public (double X, double Y) Update(ReadOnlySpan<float> gyro, ReadOnlySpan<float> accel, double dt, bool active)
    {
        dt = Math.Clamp(dt, 0, .1);
        var raw = new Vector3(gyro[0] * RadToDeg, gyro[1] * RadToDeg, gyro[2] * RadToDeg);
        if (accel.Length >= 3)
        {
            var a = new Vector3(accel[0], accel[1], accel[2]);
            var length = a.Length;
            if (length > 1)
            {
                // Low-passed accelerometer = which way is up, without the hand's own movements.
                var k = _hasGravity ? 1 - Math.Exp(-dt / .25) : 1;
                _gravity = (_gravity + (a / length - _gravity) * k).Normalized();
                _hasGravity = true;
            }
        }

        if (_calibrateLeft > 0)
        {
            _sum += raw; _min = Vector3.Min(_min, raw); _max = Vector3.Max(_max, raw); _samples++;
            _calibrateLeft -= dt;
            if (_calibrateLeft <= 0)
            {
                var spread = _max - _min;
                // Still = steady readings near zero; a steady turn is steady too, but no gyro drifts by 10 °/s.
                var still = _samples >= 20 && Math.Max(spread.X, Math.Max(spread.Y, spread.Z)) < CalibrationSpreadDps
                    && (_sum / _samples).Length < MaxBiasDps;
                if (still) { _bias = _sum / _samples; _still = 0; }
                Volatile.Write(ref _calibrationResult, still ? 1 : -1);
            }
            return (0, 0);
        }

        var c = raw - _bias;
        // Resting controller: whatever it still reports is drift, so the bias follows it slowly.
        if (c.Length < StillDps) _still += dt; else _still = 0;
        if (_still > StillSeconds) { _bias += c * Math.Min(1, dt / 2); c = raw - _bias; }

        if (!active) { _smoothYaw = _smoothPitch = 0; return (0, 0); }

        // Player space: turn around the room's vertical axis, however the pad is rolled or pitched.
        var yaw = c.Y;
        if (_hasGravity)
        {
            var world = c.Y * _gravity.Y + c.Z * _gravity.Z;
            yaw = Math.Sign(world) * Math.Min(Math.Abs(world) * YawRelax, Math.Sqrt(c.Y * c.Y + c.Z * c.Z));
        }
        var pitch = c.X;

        var magnitude = Math.Sqrt(yaw * yaw + pitch * pitch);
        if (magnitude < TightenDps) { yaw *= magnitude / TightenDps; pitch *= magnitude / TightenDps; magnitude *= magnitude / TightenDps; }
        if (magnitude < GateDps) { _smoothYaw = _smoothPitch = 0; return (0, 0); }

        // Tiered smoothing: tiny motions are averaged (steady aim), larger ones pass through directly.
        var k2 = 1 - Math.Exp(-dt / .03);
        _smoothYaw += (yaw - _smoothYaw) * k2; _smoothPitch += (pitch - _smoothPitch) * k2;
        var direct = Math.Clamp((magnitude - SmoothDps / 2) / (SmoothDps / 2), 0, 1);
        yaw = yaw * direct + _smoothYaw * (1 - direct);
        pitch = pitch * direct + _smoothPitch * (1 - direct);

        var scale = Math.Clamp(Sensitivity, .05, 10) / FullScaleDps;
        var x = -yaw * scale;
        var y = pitch * scale * (InvertY ? -1 : 1);
        var length2 = Math.Sqrt(x * x + y * y);
        if (length2 <= 0) return (0, 0);
        var deadzone = Math.Clamp(AntiDeadzone, 0, .6);
        var output = Math.Min(1, deadzone + (1 - deadzone) * length2);
        return (x / length2 * output, y / length2 * output);
    }

    /// <summary>Adds gyro deflection to a stick and keeps the result on the unit circle.</summary>
    public static (double X, double Y) Mix(double stickX, double stickY, (double X, double Y) gyro)
    {
        var x = stickX + gyro.X; var y = stickY + gyro.Y;
        var length = Math.Sqrt(x * x + y * y);
        return length > 1 ? (x / length, y / length) : (x, y);
    }

    private readonly record struct Vector3(double X, double Y, double Z)
    {
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        public Vector3 Normalized() { var l = Length; return l > 0 ? this / l : new(0, 1, 0); }
        public static Vector3 operator +(Vector3 a, Vector3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vector3 operator *(Vector3 a, double k) => new(a.X * k, a.Y * k, a.Z * k);
        public static Vector3 operator /(Vector3 a, double k) => new(a.X / k, a.Y / k, a.Z / k);
        public static Vector3 Min(Vector3 a, Vector3 b) => new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z));
        public static Vector3 Max(Vector3 a, Vector3 b) => new(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z));
    }
}
