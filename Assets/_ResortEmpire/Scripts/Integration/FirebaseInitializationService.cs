using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Firebase;
using Firebase.Auth;
using Firebase.Firestore;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace ResortEmpire.Gameplay.Integration
{
    /// <summary>Optional Firebase identity; local progression never depends on this service.</summary>
    public sealed class FirebaseInitializationService : MonoBehaviour
    {
        private const string PreviousUidKey = "ResortEmpire.Firebase.PreviousUid.v1";
        private const float RetryIntervalSeconds = 20f;
        private static FirebaseInitializationService instance;
        private FirebaseApp app;
        private FirebaseAuth auth;
        private bool attemptInProgress;
        private bool diagnosticInProgress;
        private float nextAttempt;
        private string authenticatedUid;

        /// <summary>Firebase identity only; it is not the local save ProfileId.</summary>
        public string AuthenticatedUid => authenticatedUid;
        public bool IdentityMismatch { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void StartService()
        {
            if (instance != null) return;
            var owner = new GameObject("Firebase Initialization Service");
            DontDestroyOnLoad(owner);
            instance = owner.AddComponent<FirebaseInitializationService>();
            owner.AddComponent<FirebaseTrackingService>();
        }

        private void Start() => TryStartInitialization();

        private void Update()
        {
            if (authenticatedUid != null && auth != null && auth.CurrentUser?.UserId != authenticatedUid)
            {
                authenticatedUid = null;
                Debug.LogWarning("[Firebase Auth] Player session changed; cloud operations are blocked until the established identity returns.");
            }
            if (!attemptInProgress && authenticatedUid == null && !IdentityMismatch
                && Time.realtimeSinceStartup >= nextAttempt)
                TryStartInitialization();
        }

        private void OnApplicationPause(bool paused)
        {
            if (!paused && authenticatedUid == null && !IdentityMismatch)
                nextAttempt = 0f;
        }

        private void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        private async void TryStartInitialization()
        {
            if (attemptInProgress || authenticatedUid != null || IdentityMismatch) return;
            attemptInProgress = true;
            try
            {
                if (app == null)
                {
                    Debug.Log("[Firebase] Initializing...");
                    var status = await FirebaseApp.CheckAndFixDependenciesAsync();
                    if (status != DependencyStatus.Available)
                    {
                        Debug.LogWarning("[Firebase] Initialization failed: " + status);
                        return;
                    }
                    var initializedApp = FirebaseApp.DefaultInstance;
                    auth = FirebaseAuth.GetAuth(initializedApp);
                    app = initializedApp;
                    Debug.Log("[Firebase] Initialization successful");
                }

                // Unity invokes this method on its main thread; await resumes on its synchronization context.
                var user = auth.CurrentUser;
                var restored = user != null;
                var previousUid = PlayerPrefs.GetString(PreviousUidKey, string.Empty);
                if (user == null && !string.IsNullOrEmpty(previousUid))
                {
                    // Do not silently create a replacement account after an established session is lost.
                    Debug.LogWarning("[Firebase] Offline or unavailable: previous player session is not available; automatic replacement is blocked.");
                    return;
                }
                if (user == null)
                    user = (await auth.SignInAnonymouslyAsync()).User;
                if (user == null || string.IsNullOrEmpty(user.UserId))
                    throw new InvalidOperationException("Authentication returned no player.");
                if (!string.IsNullOrEmpty(previousUid) && previousUid != user.UserId)
                {
                    IdentityMismatch = true;
                    Debug.LogError("[Firebase Auth] Player identity changed; cloud operations are blocked to protect local saves.");
                    return;
                }
                if (string.IsNullOrEmpty(previousUid))
                {
                    PlayerPrefs.SetString(PreviousUidKey, user.UserId);
                    PlayerPrefs.Save();
                }
                authenticatedUid = user.UserId;
                Debug.Log(restored ? "[Firebase Auth] Existing player session restored" : "[Firebase Auth] Anonymous authentication successful");
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Firebase] Offline or unavailable: " + exception.GetType().Name + ": " + exception.Message);
                if (app == null) Debug.LogWarning("[Firebase] Initialization failed");
            }
            finally
            {
                attemptInProgress = false;
                nextAttempt = Time.realtimeSinceStartup + RetryIntervalSeconds;
            }
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        [ContextMenu("Firebase/Log authenticated UID")]
        public void LogAuthenticatedUid()
        {
            Debug.Log("[Firebase Auth] UID: " + (authenticatedUid ?? "unavailable"));
        }

        [ContextMenu("Firebase/Run Firestore connection test")]
        public async void RunConnectionTest()
        {
            if (diagnosticInProgress)
            {
                Debug.LogWarning("[Firebase] Connection test already running.");
                return;
            }
            if (auth == null || authenticatedUid == null || IdentityMismatch || auth.CurrentUser?.UserId != authenticatedUid)
            {
                Debug.LogWarning("[Firebase] Connection test requires the established authenticated player.");
                return;
            }
            diagnosticInProgress = true;
            try
            {
                var uid = authenticatedUid;
                var nonce = Guid.NewGuid().ToString("N");
                var document = FirebaseFirestore.GetInstance(app).Collection("players").Document(uid)
                    .Collection("saves").Document("_connection_test");
                var write = document.SetAsync(new Dictionary<string, object> { { "nonce", nonce }, { "kind", "connection_test" } });
                if (await Task.WhenAny(write, Task.Delay(15000)) != write)
                    Debug.LogWarning("[Firebase] Connection test is waiting for the server; the write may still be pending.");
                await write;
                var snapshot = await document.GetSnapshotAsync(Source.Server);
                if (auth.CurrentUser?.UserId != uid || !snapshot.Exists
                    || !snapshot.TryGetValue("nonce", out string value) || value != nonce)
                    throw new InvalidOperationException("Server response did not match the test write or player session.");
                Debug.Log("[Firebase] Firestore server connection test succeeded.");
            }
            catch (Exception exception)
            {
                Debug.LogWarning("[Firebase] Firestore connection test failed or is unavailable: " + exception.GetType().Name + ": " + exception.Message);
            }
            finally { diagnosticInProgress = false; }
        }

#if UNITY_EDITOR
        [MenuItem("Resort Empire/Firebase/Run connection test")]
        private static void RunConnectionTestFromMenu()
        {
            if (!Application.isPlaying || instance == null)
                Debug.LogWarning("[Firebase] Enter Play Mode before running the connection test.");
            else instance.RunConnectionTest();
        }

        [MenuItem("Resort Empire/Firebase/Log authenticated UID")]
        private static void LogUidFromMenu()
        {
            if (!Application.isPlaying || instance == null)
                Debug.LogWarning("[Firebase] Enter Play Mode before inspecting the UID.");
            else instance.LogAuthenticatedUid();
        }
#endif
#endif
    }
}
