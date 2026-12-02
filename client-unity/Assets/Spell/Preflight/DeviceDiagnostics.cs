using System;
#if UNITY_5_3_OR_NEWER
using UnityEngine;
using UnityEngine.XR;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using UnityEngine.XR.Management;
using Unity.XR.CoreUtils;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif
#endif

namespace Spell.Client.Preflight
{
    internal enum CameraPermissionResult { Waiting, Granted, Retry, Settings, Timeout }
    internal enum CameraImageResult { Waiting, Live, NoFrames, NoTextures, Stalled, NoBackground }

    internal static class CameraReadiness
    {
        internal static CameraPermissionResult Permission(bool granted, bool answered, bool dismissed,
            bool canAskAgain, float foregroundSeconds)
        {
            if (granted) return CameraPermissionResult.Granted;
            if (dismissed) return CameraPermissionResult.Retry;
            if (answered) return canAskAgain ? CameraPermissionResult.Retry : CameraPermissionResult.Settings;
            return foregroundSeconds >= 20 ? CameraPermissionResult.Timeout : CameraPermissionResult.Waiting;
        }

        internal static CameraImageResult Image(bool renderable, double textureAge, long received, float waiting)
        {
            if (renderable && textureAge < 1.5) return CameraImageResult.Live;
            if (waiting < 12) return CameraImageResult.Waiting;
            if (received == 0) return CameraImageResult.NoFrames;
            if (double.IsPositiveInfinity(textureAge)) return CameraImageResult.NoTextures;
            return textureAge >= 1.5 ? CameraImageResult.Stalled : CameraImageResult.NoBackground;
        }
    }

#if UNITY_5_3_OR_NEWER
    public sealed class DeviceDiagnostics : MonoBehaviour
    {
        enum Stage { Idle, Permission, Settings, Availability, Install, Starting, Live, Suspended, Failed }
        enum ActionKind { Start, Settings, Install }
        Stage stage;
        ActionKind action;
        public bool Running => stage == Stage.Live;
        public bool Busy => stage != Stage.Idle && stage != Stage.Live && stage != Stage.Failed;
        public string ActionLabel => action == ActionKind.Settings ? "Otvoriť povolenia aplikácie" :
            action == ActionKind.Install ? "Nainštalovať alebo aktualizovať ARCore" :
            stage == Stage.Failed ? "Skúsiť AR kameru znova" : "Spustiť AR kameru";
        public bool CanRequestLocation {
            get {
#if UNITY_ANDROID && !UNITY_EDITOR
                return Running && !locationPending && !Permission.HasUserAuthorizedPermission(Permission.FineLocation);
#else
                return false;
#endif
            }
        }
        public PoseTiming Timing {
            get {
#if UNITY_ANDROID && !UNITY_EDITOR
                return Running ? timing : default;
#else
                return default;
#endif
            }
        }
        public string Status { get; private set; } = "Spusti AR kameru. Polohu môžeš povoliť samostatne po zobrazení obrazu.";
        Camera view;
        public Pose ViewPose => new Pose(view.transform.position, view.transform.rotation);
        GameObject trackingOrigin;
        BoardCalibration boards;
        public BoardCalibration Boards => boards;
        ARCameraManager cameraManager;
        ARCameraBackground background;
        ARSession session;
        ARInputManager input;
        Spell.Client.Diagnostics.IMeasurementSink sink;
        long lastImageNs;
        long frameCount;
        double nextDisplay;
#if UNITY_ANDROID && !UNITY_EDITOR
        AndroidJavaClass gnss;
        string hardware;
        double thermalCheckAt;
        PermissionCallbacks cameraCallbacks, locationCallbacks;
        volatile bool cameraAnswered, cameraDismissed, locationAnswered, locationDismissed;
        bool locationPending, locationBlocked, leftForSettings, paused;
        string locationInfo = "Presná poloha je voliteľná.";
        float waiting, locationWaiting;
        double lastTextureAt = double.NegativeInfinity;
        long textureTimestamp, receivedFrames;
        const string CameraBlocked = "Spell.CameraSettingsNeeded";
        PoseTimeline timeline = new PoseTimeline();
        PoseTiming timing;
#endif

        const string BoardPreference = "Spell.PrintedBoards";
        static readonly string[] BoardChoices = { "Ručné · čierny štvorec 16 cm", "Tlačené PDF · celý vzor 16 cm" };
        bool printedBoards;

        public void DrawBoardChoice(GUIStyle label)
        {
            if (Busy || Running || boards != null)
            {
                GUILayout.Label(BoardChoices[printedBoards ? 1 : 0], label);
                return;
            }
            GUILayout.Label("Kalibračné terčíky", label);
            bool selected = GUILayout.SelectionGrid(printedBoards ? 1 : 0, BoardChoices, 1, GUILayout.MinHeight(76)) == 1;
            if (selected == printedBoards) return;
            printedBoards = selected;
            PlayerPrefs.SetInt(BoardPreference, selected ? 1 : 0);
            PlayerPrefs.Save();
        }

        void Awake()
        {
            printedBoards = PlayerPrefs.GetInt(BoardPreference, 0) == 1;
            var rig = new GameObject("Lokálny priestor kamery");
            trackingOrigin = rig;
            rig.SetActive(false);
            var origin = rig.AddComponent<XROrigin>();
            var offset = new GameObject("Tracking origin");
            offset.transform.SetParent(rig.transform, false);
            var cameraObject = new GameObject("AR kamera");
            cameraObject.tag = "MainCamera";
            cameraObject.transform.SetParent(offset.transform, false);
            view = cameraObject.AddComponent<Camera>();
            view.nearClipPlane = 0.1f;
            view.clearFlags = CameraClearFlags.SolidColor;
            view.backgroundColor = new Color(0.045f, 0.06f, 0.08f);
            origin.Camera = view;
            origin.CameraFloorOffsetObject = offset;
            origin.CameraYOffset = 0;
            rig.SetActive(true);
            rig.transform.SetParent(transform, false);
        }

        public void Begin()
        {
            if (Running || Busy) return;
#if UNITY_ANDROID && !UNITY_EDITOR
            Trace("camera_begin");
            try
            {
                if (CameraGranted)
                {
                    if (action == ActionKind.Install && ARSession.state == ARSessionState.NeedsInstall)
                    {
                        Enter(Stage.Install, "Čakám na inštaláciu Google Play Services pre AR.");
                        Trace("camera_ar_install");
                        StartCoroutine(ARSession.Install());
                    }
                    else CheckAvailability();
                }
                else if (action == ActionKind.Settings || PlayerPrefs.GetInt(CameraBlocked, 0) != 0 &&
                    !Permission.ShouldShowRequestPermissionRationale(Permission.Camera))
                {
                    leftForSettings = false;
                    Enter(Stage.Settings, "V nastaveniach Spell otvor Povolenia → Fotoaparát a vráť sa do hry.");
                    OpenSettings();
                    Trace("camera_settings_open");
                }
                else
                {
                    cameraAnswered = cameraDismissed = false;
                    var cb = new PermissionCallbacks();
                    cameraCallbacks = cb;
                    cb.PermissionGranted += _ => { if (cameraCallbacks == cb) cameraAnswered = true; };
                    cb.PermissionDenied += _ => { if (cameraCallbacks == cb) cameraAnswered = true; };
                    cb.PermissionRequestDismissed += _ => { if (cameraCallbacks == cb) cameraDismissed = true; };
                    Enter(Stage.Permission, "Čakám na rozhodnutie Androidu o prístupe ku kamere.");
                    Trace("camera_permission_request");
                    Permission.RequestUserPermission(Permission.Camera, cb);
                }
            }
            catch (Exception ex) { StartError(ex); }
#else
            Status = "Kontrola kamery a GNSS vyžaduje Android s ARCore.";
#endif
        }

        public void RequestLocation()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!CanRequestLocation) return;
            try
            {
                if (locationBlocked)
                {
                    locationInfo = "V nastaveniach Spell môžeš povoliť presnú polohu.";
                    OpenSettings();
                    return;
                }
                var cb = new PermissionCallbacks();
                locationCallbacks = cb;
                locationAnswered = locationDismissed = false;
                locationPending = true;
                locationWaiting = 0;
                cb.PermissionGranted += _ => { if (locationCallbacks == cb) locationAnswered = true; };
                cb.PermissionDenied += _ => { if (locationCallbacks == cb) locationAnswered = true; };
                cb.PermissionRequestDismissed += _ => { if (locationCallbacks == cb) locationDismissed = true; };
                locationInfo = "Čakám na rozhodnutie Androidu o voliteľnej polohe.";
                Trace("location_permission_request");
                Permission.RequestUserPermissions(new[] { Permission.CoarseLocation, Permission.FineLocation }, cb);
            }
            catch (Exception) { FinishLocation(false); }
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        bool CameraGranted => Permission.HasUserAuthorizedPermission(Permission.Camera);
        void Trace(string code) => GetComponent<SupportTrace>()?.Record(code);

        void Enter(Stage next, string status)
        {
            stage = next;
            waiting = 0;
            Status = status;
        }

        static void OpenSettings()
        {
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
            using var uris = new AndroidJavaClass("android.net.Uri");
            using var uri = uris.CallStatic<AndroidJavaObject>("parse", "package:" + Application.identifier);
            using var intent = new AndroidJavaObject("android.content.Intent", "android.settings.APPLICATION_DETAILS_SETTINGS", uri);
            activity.Call("startActivity", intent);
        }

        void CheckAvailability()
        {
            cameraCallbacks = null;
            action = ActionKind.Start;
            PlayerPrefs.DeleteKey(CameraBlocked);
            Trace("camera_permission_granted");
            Enter(Stage.Availability, "Prístup ku kamere je povolený. Overujem dostupnosť ARCore.");
            Trace("camera_ar_check");
        }

        void Fail(string code, string status, ActionKind next = ActionKind.Start)
        {
            Enter(Stage.Failed, status);
            action = next;
            cameraCallbacks = null;
            StopRuntime();
            Trace(code);
        }

        void StartError(Exception ex) =>
            Fail("camera_start_error", "Spustenie kamery zlyhalo (" + ex.GetType().Name + ").");

        void TickCamera(float delta)
        {
            waiting += delta;
            switch (stage)
            {
                case Stage.Permission:
                    var decision = CameraReadiness.Permission(CameraGranted, cameraAnswered, cameraDismissed,
                        cameraAnswered && Permission.ShouldShowRequestPermissionRationale(Permission.Camera), waiting);
                    if (decision == CameraPermissionResult.Granted) CheckAvailability();
                    else if (decision == CameraPermissionResult.Retry || decision == CameraPermissionResult.Settings)
                    {
                        bool blocked = decision == CameraPermissionResult.Settings;
                        if (blocked) { PlayerPrefs.SetInt(CameraBlocked, 1); PlayerPrefs.Save(); }
                        Fail(blocked ? "camera_permission_blocked" : "camera_permission_denied",
                            blocked ? "Android už nezobrazuje žiadosť o kameru. V nastaveniach Spell otvor Povolenia → Fotoaparát." :
                            "Prístup ku kamere nebol udelený. Žiadosť môžeš zopakovať.",
                            blocked ? ActionKind.Settings : ActionKind.Start);
                    }
                    else if (decision == CameraPermissionResult.Timeout)
                        Fail("camera_permission_timeout", "Android nepotvrdil výsledok žiadosti o kameru. Skús ju znova.");
                    break;
                case Stage.Settings:
                    if (CameraGranted) CheckAvailability();
                    else if (leftForSettings || waiting >= 6)
                        Fail("camera_permission_blocked", "Prístup ku kamere je stále vypnutý v povoleniach Spell.", ActionKind.Settings);
                    break;
                case Stage.Availability:
                case Stage.Install:
                    TickAvailability();
                    break;
                case Stage.Starting:
                case Stage.Live:
                    if (!CameraGranted)
                    {
                        Fail("camera_permission_denied", "Prístup ku kamere bol odobratý. Povoľ kameru znova.");
                        break;
                    }
                    TickImage();
                    break;
            }
        }

        void TickAvailability()
        {
            var loader = XRGeneralSettings.Instance?.Manager?.activeLoader;
            if (loader?.GetLoadedSubsystem<XRSessionSubsystem>() == null)
            {
                if (waiting >= 5) Fail("camera_ar_loader_missing", "V zariadení sa nespustil poskytovateľ ARCore pre Unity XR.");
                return;
            }
            switch (ARSession.state)
            {
                case ARSessionState.None:
                    StartCoroutine(ARSession.CheckAvailability());
                    break;
                case ARSessionState.Unsupported:
                    Fail("camera_ar_unsupported", "ARCore oznámil, že služba AR nie je na tomto zariadení dostupná.");
                    break;
                case ARSessionState.NeedsInstall:
                    Fail("camera_ar_install_required", "Google Play Services pre AR vyžaduje inštaláciu alebo aktualizáciu.", ActionKind.Install);
                    break;
                case ARSessionState.Ready:
                case ARSessionState.SessionTracking:
                case ARSessionState.SessionInitializing:
                    EnableRuntime();
                    break;
            }
            if ((stage == Stage.Availability && waiting >= 20) || (stage == Stage.Install && waiting >= 60))
                Fail("camera_ar_timeout", "ARCore v časovom limite nepotvrdil dostupnosť služby.");
        }

        void EnableRuntime()
        {
            ResetFrames();
            Enter(Stage.Starting, "Spúšťam kameru. Čakám na prvý obraz z ARCore.");
            Trace("camera_wait_frame");
            if (session == null) session = gameObject.AddComponent<ARSession>();
            if (input == null) input = gameObject.AddComponent<ARInputManager>();
            if (cameraManager == null) cameraManager = view.gameObject.AddComponent<ARCameraManager>();
            if (background == null) background = view.gameObject.AddComponent<ARCameraBackground>();
            session.enabled = true;
            input.enabled = true;
            cameraManager.enabled = true;
            background.enabled = true;
            cameraManager.frameReceived -= OnFrame;
            cameraManager.frameReceived += OnFrame;
            Application.onBeforeRender -= UpdateViewPose;
            Application.onBeforeRender += UpdateViewPose;
            sink = GetComponent<Spell.Client.Diagnostics.DiagnosticsUpload>()?.Sink;
            if (boards == null)
            {
                boards = gameObject.AddComponent<BoardCalibration>();
                boards.Begin(trackingOrigin, printedBoards);
            }
            else
            {
                boards.enabled = true;
                var images = trackingOrigin.GetComponent<ARTrackedImageManager>();
                if (images != null) images.enabled = true;
            }
            try { gnss ??= new AndroidJavaClass("site.arnavigator.spell.GnssProbe"); }
            catch (AndroidJavaException) { locationInfo = "Služba GNSS nie je dostupná."; }
            StartLocation();
        }

        void ResetFrames()
        {
            receivedFrames = 0;
            frameCount = 0;
            lastImageNs = textureTimestamp = 0;
            lastTextureAt = double.NegativeInfinity;
            timeline = new PoseTimeline();
            timing = default;
        }

        void StopRuntime()
        {
            ResetFrames();
            if (boards != null) boards.enabled = false;
            var images = trackingOrigin.GetComponent<ARTrackedImageManager>();
            if (images != null) images.enabled = false;
            if (background != null) background.enabled = false;
            if (cameraManager != null)
            {
                cameraManager.frameReceived -= OnFrame;
                cameraManager.enabled = false;
            }
            if (input != null) input.enabled = false;
            if (session != null) session.enabled = false;
            Application.onBeforeRender -= UpdateViewPose;
            StopLocation();
        }

        void TickImage()
        {
            double age = Time.realtimeSinceStartupAsDouble - lastTextureAt;
            var material = background.material;
            bool renderable = background.backgroundRenderingEnabled && material != null &&
                material.shader != null && material.shader.isSupported;
            var result = CameraReadiness.Image(renderable, age, receivedFrames, Running ? 0 : waiting);
            if (result == CameraImageResult.Live)
            {
                if (!Running)
                {
                    Enter(Stage.Live, "Kamera dodáva obraz.");
                    Trace("camera_first_frame");
                    nextDisplay = 0;
                }
                return;
            }
            if (Running)
            {
                Enter(Stage.Starting, "Obraz kamery sa prerušil. Čakám na novú snímku.");
                Trace("camera_wait_frame");
            }
            if (result == CameraImageResult.Waiting) return;
            if (result != CameraImageResult.NoBackground)
                Fail("camera_frame_timeout", result == CameraImageResult.NoFrames
                    ? $"ARCore nedodal žiadnu snímku. Stav {ARSession.state}, prístup poskytovateľa ku kamere {cameraManager.permissionGranted}."
                    : result == CameraImageResult.NoTextures ? $"ARCore dodal údaje snímky bez textúry obrazu. Stav {ARSession.state}."
                    : $"ARCore prestal dodávať nové snímky obrazu. Stav {ARSession.state}.");
            else
                Fail("camera_background_missing", $"ARCore dodáva obraz, ale Unity ho nevykresľuje. Pozadie {background.backgroundRenderingEnabled}, režim {cameraManager.currentRenderingMode}, shader {material?.shader?.name ?? "chýba"}.");
        }

        void StartLocation()
        {
            if (gnss == null || !Permission.HasUserAuthorizedPermission(Permission.FineLocation)) return;
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                gnss.CallStatic("start", activity);
                locationInfo = "Presná poloha je povolená.";
            }
            catch (AndroidJavaException) { locationInfo = "Služba GNSS sa nespustila."; }
        }

        void StopLocation()
        {
            try { gnss?.CallStatic("stop"); }
            catch (AndroidJavaException) { locationInfo = "Služba GNSS nie je dostupná."; }
        }

        void FinishLocation(bool granted)
        {
            locationPending = false;
            locationCallbacks = null;
            locationBlocked = !granted && locationAnswered && !locationDismissed &&
                !Permission.ShouldShowRequestPermissionRationale(Permission.FineLocation);
            locationInfo = granted ? "Presná poloha je povolená." : "Presná poloha je vypnutá. Kamera môže pokračovať.";
            Trace(granted ? "location_permission_granted" : "location_permission_denied");
            if (granted && Running) StartLocation();
        }

        void OnApplicationFocus(bool focused)
        {
            if (!focused && stage == Stage.Settings) leftForSettings = true;
        }

        void OnApplicationPause(bool value)
        {
            paused = value;
            if (value)
            {
                if (stage == Stage.Settings) leftForSettings = true;
                if (stage != Stage.Starting && stage != Stage.Live) return;
                Enter(Stage.Suspended, "Kamera je pozastavená.");
                ResetFrames();
                StopLocation();
                Trace("camera_suspended");
            }
            else if (stage == Stage.Suspended)
            {
                Enter(Stage.Starting, "Po návrate čakám na nový obraz kamery.");
                Trace("camera_resumed");
                StartLocation();
            }
        }
#endif

        void UpdateViewPose()
        {
            var device = InputDevices.GetDeviceAtXRNode(XRNode.CenterEye);
            if (device.TryGetFeatureValue(CommonUsages.devicePosition, out var position) &&
                device.TryGetFeatureValue(CommonUsages.deviceRotation, out var rotation))
                view.transform.SetLocalPositionAndRotation(position, rotation);
        }

        void OnFrame(ARCameraFrameEventArgs frame)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (stage != Stage.Starting && stage != Stage.Live) return;
            receivedFrames++;
            if (frame.textures == null || frame.textures.Count == 0 || frame.textures[0] == null) return;
            if (frame.timestampNs.HasValue)
            {
                if (frame.timestampNs.Value <= textureTimestamp) return;
                textureTimestamp = frame.timestampNs.Value;
            }
            lastTextureAt = Time.realtimeSinceStartupAsDouble;
            frameCount++;
            sink?.Record(Spell.Client.Diagnostics.Measure.VisualFrame);
            boards?.CameraFrame();
            if (frame.timestampNs.HasValue && frame.timestampNs.Value > lastImageNs)
            {
                lastImageNs = frame.timestampNs.Value;
                if (gnss != null) timeline.ObserveVisual(lastImageNs / 1000, gnss.CallStatic<long>("elapsedUs"),
                    ARSession.state == ARSessionState.SessionTracking);
            }
#endif
        }

        void Update()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (paused || !Application.isFocused) return;
            float delta = Mathf.Min(Time.unscaledDeltaTime, 0.5f);
            try
            {
                TickCamera(delta);
            }
            catch (Exception ex) { StartError(ex); return; }
            if (locationPending)
            {
                locationWaiting += delta;
                bool fine = Permission.HasUserAuthorizedPermission(Permission.FineLocation);
                if (fine || locationAnswered || locationDismissed || locationWaiting >= 20) FinishLocation(fine);
            }
            if (!Running) return;
            if (gnss != null)
            {
                long nowUs = gnss.CallStatic<long>("elapsedUs");
                long fixUs = gnss.CallStatic<long>("lastFixUs");
                if (timeline.ObserveGnss(fixUs)) sink?.Record(Spell.Client.Diagnostics.Measure.GnssFix);
                if (timeline.TryPublish(nowUs, out PoseTiming next))
                {
                    timing = next;
                    sink?.Record(Spell.Client.Diagnostics.Measure.Estimate);
                }
            }
            if (Time.unscaledTimeAsDouble < nextDisplay) return;
            nextDisplay = Time.unscaledTimeAsDouble + 0.25;
            string gps = gnss?.CallStatic<string>("status") ?? "GNSS nie je dostupné.";
            if (gnss != null && showFieldFixes && Permission.HasUserAuthorizedPermission(Permission.FineLocation))
                for (int i = 0; i < 2; i++) fieldFixes[i] = gnss.CallStatic<string>("readField", i) ?? "";
            if (gnss != null && (hardware == null || Time.unscaledTimeAsDouble >= thermalCheckAt))
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                hardware ??= gnss.CallStatic<string>("capabilities", activity);
                int thermal = gnss.CallStatic<int>("thermalStatus", activity);
                GetComponent<Spell.Client.Visuals.DuelVisuals>()?.ApplyThermalStatus(thermal);
                sink?.Record(Spell.Client.Diagnostics.Measure.Thermal, thermal);
                thermalCheckAt = Time.unscaledTimeAsDouble + 5;
            }
            var occlusion = XRGeneralSettings.Instance?.Manager?.activeLoader?.GetLoadedSubsystem<XROcclusionSubsystem>();
            string depth = occlusion?.subsystemDescriptor.environmentDepthImageSupported.ToString() ?? "nedostupná";
            string pose = view.transform.localPosition.ToString("F2");
            string support = timing.HasRecentTracking ? "čerstvé" : "neisté";
            Status = $"Kamera dodáva obraz. ARCore {ARSession.state}\nSnímky kamery {frameCount}\n{hardware}\nHĺbka {depth}\nLokálna poloha (m) {pose}\n{locationInfo}\n{gps}\nOdhady {timing.Sequence}, sledovanie {support}.\n{boards.Status}";
            var world = view.transform.position;
            bool usable = boards.TryGetSharedFrame(out var fieldFrame) && timing.HasRecentTracking;
            Status += "\n" + FieldReadout.Format(usable ? fieldFrame : null,
                new System.Numerics.Vector3(world.x, world.y, world.z));
#endif
        }

        bool showFieldFixes;
        readonly string[] fieldFixes = { "", "" };
        public void DrawFieldFixes(GUIStyle label)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Running || gnss == null || !Permission.HasUserAuthorizedPermission(Permission.FineLocation)) return;
            showFieldFixes = GUILayout.Toggle(showFieldFixes, "M2 · súkromné meranie GNSS pri terčíkoch");
            if (!showFieldFixes) return;
            GUILayout.Label("Prilož telefón k stredu vybraného terčíka. Zapíš posun antény. Súradnice ostávajú v pamäti zariadenia.", label);
            for (int i = 0; i < 2; i++)
            {
                if (GUILayout.Button("Zmerať pri terčíku " + (i == 0 ? "A" : "B"), GUILayout.MinHeight(44)))
                    gnss.CallStatic("armField", i);
                if (fieldFixes[i].Length > 0) GUILayout.Label(fieldFixes[i], label);
            }
            if (GUILayout.Button("Vymazať obe merania", GUILayout.MinHeight(44)))
            {
                gnss.CallStatic("clearField");
                fieldFixes[0] = fieldFixes[1] = "";
            }
#endif
        }

        void OnDestroy()
        {
            Application.onBeforeRender -= UpdateViewPose;
            if (cameraManager != null) cameraManager.frameReceived -= OnFrame;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (gnss != null)
            {
                gnss.CallStatic("stop");
                gnss.Dispose();
            }
#endif
        }
    }
#endif
}
