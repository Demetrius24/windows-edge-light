namespace EdgeLight.Core.Camera;

/// <summary>
/// Джерело даних про використання камери. Єдина точка, де spike торкається ОС.
/// Реалізації: <see cref="RegistryCameraUsageSource"/> (реальний реєстр) і
/// <see cref="Spikes.MutableCameraUsageSource"/> / синтетичні — для тестів і симуляції.
/// </summary>
public interface ICameraUsageSource
{
    CameraUsageSnapshot Read();
}
