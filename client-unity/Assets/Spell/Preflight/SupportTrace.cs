using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace Spell.Client.Preflight
{
    [DisallowMultipleComponent]
    public sealed class SupportTrace : MonoBehaviour
    {
        public string DeviceCode { get; private set; } = "";
        string secret;
        SupportQueue queue;
        bool paused;
        readonly Stopwatch clock = Stopwatch.StartNew();

        void Awake()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                using var vault = new AndroidJavaClass("site.arnavigator.spell.FounderVault");
                secret = vault.CallStatic<string>("supportIdentity", activity);
                using var manager = activity.Call<AndroidJavaObject>("getPackageManager");
                using var package = manager.Call<AndroidJavaObject>("getPackageInfo", activity.Call<string>("getPackageName"), 0);
                int build = package.Get<int>("versionCode");
                using var android = new AndroidJavaClass("android.os.Build$VERSION");
                int sdk = android.GetStatic<int>("SDK_INT");
                using var privateFiles = activity.Call<AndroidJavaObject>("getNoBackupFilesDir");
                var directory = Path.Combine(privateFiles.Call<string>("getAbsolutePath"), "support-v1");
                var codes = vault.CallStatic<string>("supportEventCodes", activity).Split(new[]{'\r','\n'}, StringSplitOptions.RemoveEmptyEntries);
                string device = SupportQueue.DeviceCodeFor(secret);
                queue = new SupportQueue(directory, device, build, sdk, SystemInfo.deviceModel, codes, DateTime.UtcNow);
                DeviceCode = device;
                Record("app_start");
                StartCoroutine(Upload());
            }
            catch (Exception e) when (e is AndroidJavaException || StorageError(e) || e is ArgumentException)
            {
                UnityEngine.Debug.LogWarning("Podporná diagnostika telefónu sa nespustila.");
            }
#endif
        }

        public void SetSeat(string supportRoom, string role) => queue?.SetSeat(supportRoom ?? "", role ?? "");
        public void ClearSeat() => queue?.SetSeat("", "");
        public void Record(string code)
        {
            try { queue?.Record(code, clock.ElapsedMilliseconds, DateTime.UtcNow); }
            catch (Exception e) when (StorageError(e)) { /* Keep pending data in memory and retry locally. */ }
        }

        void OnApplicationPause(bool isPaused)
        {
            if (isPaused == paused) return;
            paused = isPaused;
            Record(isPaused ? "app_background" : "app_resume");
        }

        static bool StorageError(Exception e) => e is IOException || e is UnauthorizedAccessException;

        IEnumerator Upload()
        {
            var delivery = new SupportDelivery();
            while (true)
            {
                SupportBatch batch = null;
                try { batch = queue.Next(DateTime.UtcNow, delivery.Limit); }
                catch (Exception e) when (StorageError(e)) { }
                if (batch == null) { yield return new WaitForSecondsRealtime(1); continue; }
                using var req = new UnityWebRequest(GuestInvite.ServerOrigin + "/v1/diagnostics/support", "POST");
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(batch)));
                req.redirectLimit = 0;
                req.timeout = 10;
                req.SetRequestHeader("Content-Type", "application/json");
                req.SetRequestHeader("X-Spell-Device", secret);
                yield return req.SendWebRequest();
                long status = req.responseCode;
                if (status == 204 && req.result != UnityWebRequest.Result.Success) status = 0;
                int.TryParse(req.GetResponseHeader("Retry-After"), out int retryAfter);
                int wait = 2;
                try { wait = delivery.Complete(queue, batch, status, retryAfter); }
                catch (Exception e) when (StorageError(e)) { }
                if (wait > 0) yield return new WaitForSecondsRealtime(wait);
            }
        }

    }
}
