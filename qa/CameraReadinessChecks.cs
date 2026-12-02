using Spell.Client.Preflight;

internal static class CameraReadinessChecks
{
    public static void Run()
    {
        static void Check(bool ok, string detail)
        {
            if (!ok) throw new Exception("Camera readiness: " + detail);
        }
        Check(CameraReadiness.Permission(false, false, false, false, 1) == CameraPermissionResult.Waiting,
            "first prompt cannot imply a permanent denial");
        Check(CameraReadiness.Permission(true, false, false, false, 1) == CameraPermissionResult.Granted,
            "a grant must proceed even without a callback");
        Check(CameraReadiness.Permission(false, true, false, true, 1) == CameraPermissionResult.Retry,
            "first denial can retry");
        Check(CameraReadiness.Permission(false, true, false, false, 1) == CameraPermissionResult.Settings,
            "permanent denial needs app settings");
        Check(CameraReadiness.Permission(false, true, true, false, 1) == CameraPermissionResult.Retry,
            "dismissal can retry");
        Check(CameraReadiness.Permission(false, false, false, false, 20) == CameraPermissionResult.Timeout,
            "missing callback must leave wait state");

        Check(CameraReadiness.Image(true, 0.1, 3, 0) == CameraImageResult.Live, "fresh image and renderer");
        Check(CameraReadiness.Image(true, 1.5, 3, 0) == CameraImageResult.Waiting, "frozen last frame");
        Check(CameraReadiness.Image(true, double.PositiveInfinity, 0, 12) == CameraImageResult.NoFrames,
            "before the first frame and on return from QR/settings");
        Check(CameraReadiness.Image(true, double.PositiveInfinity, 2, 12) == CameraImageResult.NoTextures,
            "camera metadata without textures");
        Check(CameraReadiness.Image(true, 3, 4, 12) == CameraImageResult.Stalled, "no fresh texture");
        Check(CameraReadiness.Image(false, 0.1, 8, 12) == CameraImageResult.NoBackground,
            "texture received but cannot render");
        Console.WriteLine("PASS camera permission recovery, timeout and rendered frame readiness");
    }
}
