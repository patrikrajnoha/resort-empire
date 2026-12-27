using System;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

namespace ResortEmpire.UI
{
    /// <summary>
    /// Displays the resort ocean as a video or as waves over a painted texture.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public sealed class OceanVideoBackground : MonoBehaviour
    {
        private const int LoopBridgeFrameCount = 2;
        private static readonly int OceanElapsedCyclesId = Shader.PropertyToID("_OceanElapsedCycles");

        [SerializeField] private VideoClip videoClip;
        [SerializeField] private Image fallbackImage;
        [SerializeField] private RawImage videoImage;
        [SerializeField] private Texture2D loopBridgeTexture;
        [SerializeField] private bool useShaderOcean;
        [SerializeField] private Material shaderOceanMaterial;
        [SerializeField] private Rect shaderOceanUvRect = new Rect(0f, 0f, 1f, 1f);
        // Maps the encoded crop back onto the full ocean rect so it stays
        // aligned with the fallback and the island.
        [SerializeField] private Rect videoUvRect = new Rect(0f, 0f, 1f, 1f);
        [SerializeField] private bool playOnEnable = true;
        [SerializeField] private bool pauseWhenApplicationIsPaused = true;

        private VideoPlayer videoPlayer;
        private Material videoDisplayMaterial;
        private RenderTexture playbackTexture;
        private bool shaderOceanActive;
        private int loopBridgeFrame = -1;
        private bool isApplicationPaused;
        private bool wasPlayingBeforePause;
        private double? previousCycleTime;
        private double elapsedCycles;
        private bool usedVideoClock;

        public bool IsPlaying => videoPlayer != null && videoPlayer.isPlaying;
        public static float NormalizedCyclePhase { get; private set; }

        private void Awake()
        {
            CacheReferences();
            if (videoImage != null)
            {
                // The prefab displays the shader ocean in Edit Mode. Video
                // playback still needs the normal UI material at runtime.
                videoDisplayMaterial = videoImage.material == shaderOceanMaterial
                    ? null
                    : videoImage.material;
                videoImage.material = videoDisplayMaterial;
            }

            ConfigureVideoPlayer();
            ShowFallback();
            KeepAtBackOfCanvas();
        }

        private void OnEnable()
        {
            CacheReferences();
            KeepAtBackOfCanvas();

            if (useShaderOcean && videoImage != null && shaderOceanMaterial != null &&
                shaderOceanMaterial.mainTexture != null && shaderOceanMaterial.shader != null &&
                shaderOceanMaterial.shader.isSupported && shaderOceanMaterial.HasProperty("_FlowTex") &&
                shaderOceanMaterial.GetTexture("_FlowTex") != null)
            {
                ShowShaderOcean();
                return;
            }

            if (shaderOceanActive)
            {
                shaderOceanActive = false;
                if (videoImage != null)
                    videoImage.material = videoDisplayMaterial;

                ShowFallback();
            }

            if (playOnEnable)
                PrepareVideo();
        }

        private void Update()
        {
            if (isApplicationPaused)
                return;

            if (loopBridgeFrame >= 0)
                UpdateLoopBridge();

            UpdateSynchronizedCycle();
        }

        private void OnDisable()
        {
            if (videoPlayer != null && videoPlayer.isPlaying)
                videoPlayer.Pause();
        }

        private void LateUpdate()
        {
            KeepAtBackOfCanvas();
        }

        private void UpdateSynchronizedCycle()
        {
            double duration = videoClip != null ? Math.Max(videoClip.length, 0.001d) : 6d;
            bool useVideoClock = !shaderOceanActive && videoPlayer != null && videoPlayer.isPrepared &&
                videoImage != null && videoImage.enabled;
            double cycleTime = (useVideoClock ? videoPlayer.clockTime : Time.unscaledTimeAsDouble) / duration;

            // The foam moves at fractional rates and needs an unwrapped clock.
            if (previousCycleTime.HasValue && useVideoClock == usedVideoClock)
            {
                double delta = cycleTime - previousCycleTime.Value;
                if (useVideoClock && delta < -0.5d)
                    delta += 1d;

                elapsedCycles += Math.Max(delta, 0d);
            }

            previousCycleTime = cycleTime;
            usedVideoClock = useVideoClock;
            double synchronizedCycle = shaderOceanActive ? elapsedCycles : cycleTime;
            NormalizedCyclePhase = Mathf.Repeat((float)(synchronizedCycle % 1d), 1f);
            Shader.SetGlobalFloat(OceanElapsedCyclesId, (float)elapsedCycles);
        }

        private void OnApplicationPause(bool paused)
        {
            if (!pauseWhenApplicationIsPaused || videoPlayer == null || paused == isApplicationPaused)
                return;

            isApplicationPaused = paused;
            if (paused)
            {
                previousCycleTime = null;
                wasPlayingBeforePause = videoPlayer.isPlaying;
                if (wasPlayingBeforePause)
                    videoPlayer.Pause();
                return;
            }

            if (wasPlayingBeforePause && videoPlayer.isPrepared && isActiveAndEnabled)
                videoPlayer.Play();

            wasPlayingBeforePause = false;
        }

        private void OnDestroy()
        {
            if (videoPlayer != null)
            {
                videoPlayer.prepareCompleted -= HandlePrepareCompleted;
                videoPlayer.errorReceived -= HandleVideoError;
                videoPlayer.frameReady -= HandleFirstFrameReady;
                videoPlayer.loopPointReached -= HandleLoopPointReached;
                videoPlayer.Stop();
                videoPlayer.targetTexture = null;
            }

            ReleasePlaybackTexture();
        }

        private void ShowShaderOcean()
        {
            shaderOceanActive = true;
            loopBridgeFrame = -1;
            if (playbackTexture != null)
            {
                videoPlayer.Stop();
                videoPlayer.targetTexture = null;
                ReleasePlaybackTexture();
            }

            videoImage.material = shaderOceanMaterial;
            videoImage.texture = shaderOceanMaterial.mainTexture;
            videoImage.uvRect = shaderOceanUvRect;
            videoImage.enabled = true;
            if (fallbackImage != null)
                fallbackImage.enabled = false;

            if (!isApplicationPaused)
                UpdateSynchronizedCycle();
        }

        private void ReleasePlaybackTexture()
        {
            if (playbackTexture != null)
            {
                playbackTexture.Release();
                Destroy(playbackTexture);
                playbackTexture = null;
            }
        }

        private void CacheReferences()
        {
            if (fallbackImage == null)
                fallbackImage = GetComponent<Image>();

            if (videoImage == null)
                videoImage = GetComponentInChildren<RawImage>(true);

            if (videoPlayer == null)
                videoPlayer = GetComponent<VideoPlayer>();

            if (videoPlayer == null)
                videoPlayer = gameObject.AddComponent<VideoPlayer>();
        }

        private void CreatePlaybackTexture()
        {
            if (playbackTexture == null)
            {
                // Match the imported video size to avoid scaling into the render target.
                playbackTexture = new RenderTexture((int)videoClip.width, (int)videoClip.height, 0, RenderTextureFormat.ARGB32)
                {
                    name = "OceanBackgroundPlayback",
                    filterMode = FilterMode.Bilinear,
                    anisoLevel = 0,
                    wrapMode = TextureWrapMode.Clamp,
                    useMipMap = false,
                    autoGenerateMips = false
                };
            }

            if (!playbackTexture.IsCreated())
                playbackTexture.Create();
        }

        private void ConfigureVideoPlayer()
        {
            videoPlayer.playOnAwake = false;
            videoPlayer.source = VideoSource.VideoClip;
            videoPlayer.clip = videoClip;
            videoPlayer.renderMode = VideoRenderMode.RenderTexture;
            videoPlayer.isLooping = true;
            videoPlayer.waitForFirstFrame = true;
            videoPlayer.skipOnDrop = true;
            videoPlayer.audioOutputMode = VideoAudioOutputMode.None;
            videoPlayer.sendFrameReadyEvents = false;

            if (videoImage != null)
                videoImage.uvRect = videoUvRect;

            videoPlayer.prepareCompleted -= HandlePrepareCompleted;
            videoPlayer.errorReceived -= HandleVideoError;
            videoPlayer.frameReady -= HandleFirstFrameReady;
            videoPlayer.loopPointReached -= HandleLoopPointReached;
            videoPlayer.prepareCompleted += HandlePrepareCompleted;
            videoPlayer.errorReceived += HandleVideoError;
            videoPlayer.frameReady += HandleFirstFrameReady;
            videoPlayer.loopPointReached += HandleLoopPointReached;
        }

        private void PrepareVideo()
        {
            if (videoPlayer == null || videoClip == null || videoImage == null)
            {
                HandleVideoError(videoPlayer, "Ocean video clip or display is missing.");
                return;
            }

            if (videoPlayer.isPrepared && playbackTexture != null && playbackTexture.IsCreated())
            {
                HandlePrepareCompleted(videoPlayer);
                return;
            }

            CreatePlaybackTexture();
            if (!playbackTexture.IsCreated())
            {
                HandleVideoError(videoPlayer, "Ocean playback texture could not be created.");
                return;
            }

            loopBridgeFrame = -1;
            ShowFallback();
            videoPlayer.targetTexture = playbackTexture;
            videoPlayer.sendFrameReadyEvents = true;
            if (videoPlayer.isPrepared)
                HandlePrepareCompleted(videoPlayer);
            else
                videoPlayer.Prepare();
        }

        private void HandlePrepareCompleted(VideoPlayer source)
        {
            if (!isActiveAndEnabled)
                return;

            if (isApplicationPaused)
                wasPlayingBeforePause = true;
            else
                source.Play();
        }

        private void HandleFirstFrameReady(VideoPlayer source, long frameIndex)
        {
            source.sendFrameReadyEvents = false;
            ShowVideo();
        }

        private void HandleLoopPointReached(VideoPlayer source)
        {
            if (!isActiveAndEnabled || isApplicationPaused || !source.isLooping ||
                videoImage == null || !videoImage.enabled || loopBridgeTexture == null)
                return;

            if (source.frame > 0 && (ulong)source.frame < source.frameCount / 2)
                return;

            ShowLoopBridgeFrame(0);
        }

        private void UpdateLoopBridge()
        {
            double clock = videoPlayer.clockTime;
            if (clock >= videoClip.length * 0.5d)
                return;

            int scheduledFrame = (int)(Math.Max(0d, clock) * videoClip.frameRate);
            int firstLiveFrame = Mathf.Clamp(scheduledFrame, 1, LoopBridgeFrameCount);
            long decodedFrame = videoPlayer.frame;
            if (decodedFrame >= firstLiveFrame && (ulong)decodedFrame < videoPlayer.frameCount / 2)
            {
                loopBridgeFrame = -1;
                ShowVideo();
                return;
            }

            int bridgeFrame = Mathf.Min(scheduledFrame, LoopBridgeFrameCount - 1);
            if (bridgeFrame != loopBridgeFrame)
                ShowLoopBridgeFrame(bridgeFrame);
        }

        private void ShowLoopBridgeFrame(int frame)
        {
            // These decoded frames are stacked bottom to top in playback order.
            loopBridgeFrame = frame;
            Rect uv = videoUvRect;
            uv.y = (uv.y + frame) / LoopBridgeFrameCount;
            uv.height /= LoopBridgeFrameCount;
            videoImage.texture = loopBridgeTexture;
            videoImage.uvRect = uv;
        }

        private void ShowVideo()
        {
            if (videoImage != null)
            {
                videoImage.texture = playbackTexture;
                videoImage.uvRect = videoUvRect;
                videoImage.enabled = true;
            }

            if (fallbackImage != null)
                fallbackImage.enabled = false;
        }

        private void HandleVideoError(VideoPlayer source, string message)
        {
            loopBridgeFrame = -1;
            if (source != null)
            {
                source.sendFrameReadyEvents = false;
                source.Stop();
            }

            ShowFallback();
            Debug.LogError($"Ocean background video could not be prepared or played: {message}", this);
        }

        private void ShowFallback()
        {
            if (fallbackImage != null)
                fallbackImage.enabled = true;

            if (videoImage != null)
                videoImage.enabled = false;
        }

        private void KeepAtBackOfCanvas()
        {
            if (transform.parent != null && transform.GetSiblingIndex() != 0)
                transform.SetAsFirstSibling();
        }
    }
}
