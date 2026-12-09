namespace Efur.Desktop;

internal readonly record struct WheelFrame(double Position,double Velocity);
internal static class SmoothWheel
{
    // Exact critically damped motion, independent of the display refresh rate.
    internal static WheelFrame Advance(double position,double velocity,double target,double seconds)
    {
        double dt=Math.Clamp(seconds,0,.05),frequency=24;
        double error=position-target,decay=Math.Exp(-frequency*dt),step=(velocity+frequency*error)*dt;
        return new(target+(error+step)*decay,(velocity-frequency*step)*decay);
    }
}
