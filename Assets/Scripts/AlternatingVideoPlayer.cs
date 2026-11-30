using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Video;

[RequireComponent(typeof(VideoPlayer))]
public class AlternatingVideoPlayer : MonoBehaviour
{
    [SerializeField] private VideoPlayer videoPlayer;
    [SerializeField] private VideoClip[] clips;
    [SerializeField] private float switchInterval = 60f;

    [Header("Fever Time")]
    [SerializeField] private VideoClip feverClip;
    [SerializeField] private int feverComboThreshold = 10;
    [Tooltip("피버 중 Skybox 노출 (기본 노출 대비 배율)")]
    [SerializeField, Range(0.1f, 1.5f)] private float feverBrightness = 0.8f;
    [Tooltip("피버 영상은 흰 바탕의 파스텔 영상이라 그대로 두면 화면이 하얗게 뜬다. 피버 중 배경에 이 색을 곱해 네온 톤으로 바꾼다 (0.5 회색 = 원본 색)")]
    [SerializeField] private Color feverTint = new Color(0.45f, 0.18f, 0.5f, 0.5f);
    [Tooltip("피버 중 블룸 Threshold. 밝은 피버 영상 전체가 블룸으로 번져 화면이 뿌옇게 되는 것을 막는다. " +
             "영상(밝기 1 이하)은 번지지 않고, HDR 색을 쓰는 비주얼라이저·세이버만 빛나도록 1 보다 크게 둔다")]
    [SerializeField] private float feverBloomThreshold = 1.1f;
    [SerializeField] private float brightnessFadeSpeed = 3f;

    private float elapsed;
    private int currentIndex;
    private bool isFever;

    /// <summary>피버 배경 전환 진행도 (0 = 평소, 1 = 피버). FeverConstellation 이 같은 타이밍으로 나타나도록 사용한다.</summary>
    public static float FeverBlend { get; private set; }
    private double resumeTime;
    private double pendingStartTime = -1;
    private long lastFrame = -1;
    private float stallTimer;
    private const float stallRestartSeconds = 1.5f;

    private static readonly int ExposureId = Shader.PropertyToID("_Exposure");
    private static readonly int TintId = Shader.PropertyToID("_Tint");
    private Material skyboxInstance;
    private float baseExposure = 1f;
    private Color baseTint = new Color(0.5f, 0.5f, 0.5f, 0.5f);
    private float currentBrightness = 1f;
    private Bloom bloom;
    private float baseBloomThreshold;
    private bool baseBloomThresholdOverride;

    private void Awake()
    {
        if (videoPlayer == null)
        {
            videoPlayer = GetComponent<VideoPlayer>();
        }
        videoPlayer.prepareCompleted += OnPrepared;

        FeverBlend = 0f;
        if (GetComponent<FeverConstellation>() == null)
        {
            gameObject.AddComponent<FeverConstellation>();
        }

        // 원본 머티리얼 에셋을 건드리지 않도록 Skybox 복사본에서 노출을 조절한다
        if (RenderSettings.skybox != null && RenderSettings.skybox.HasProperty(ExposureId))
        {
            skyboxInstance = new Material(RenderSettings.skybox);
            baseExposure = skyboxInstance.GetFloat(ExposureId);
            if (skyboxInstance.HasProperty(TintId)) baseTint = skyboxInstance.GetColor(TintId);
            RenderSettings.skybox = skyboxInstance;
        }

        // volume.profile 은 공유 프로필의 복사본을 만들어 주므로 에셋은 바뀌지 않는다
        foreach (var volume in FindObjectsByType<Volume>(FindObjectsSortMode.None))
        {
            if (!volume.isGlobal || volume.sharedProfile == null) continue;
            if (volume.profile.TryGet(out bloom))
            {
                baseBloomThreshold = bloom.threshold.value;
                baseBloomThresholdOverride = bloom.threshold.overrideState;
                break;
            }
        }
    }

    private void OnDestroy()
    {
        if (videoPlayer != null)
        {
            videoPlayer.prepareCompleted -= OnPrepared;
        }

        if (skyboxInstance != null)
        {
            Destroy(skyboxInstance);
        }
    }

    private void UpdateBrightness()
    {
        if (skyboxInstance == null)
        {
            return;
        }

        float target = isFever ? feverBrightness : 1f;
        currentBrightness = Mathf.MoveTowards(currentBrightness, target, brightnessFadeSpeed * Time.unscaledDeltaTime);
        skyboxInstance.SetFloat(ExposureId, baseExposure * currentBrightness);

        // 밝기 전환과 같은 진행도로 색과 블룸을 옮긴다 (0 = 평소, 1 = 피버)
        float t = Mathf.Approximately(feverBrightness, 1f) ? (isFever ? 1f : 0f)
            : Mathf.InverseLerp(1f, feverBrightness, currentBrightness);
        FeverBlend = t;
        if (skyboxInstance.HasProperty(TintId))
        {
            skyboxInstance.SetColor(TintId, Color.Lerp(baseTint, feverTint, t));
        }

        if (bloom != null)
        {
            bool active = t > 0.001f;
            bloom.threshold.overrideState = active || baseBloomThresholdOverride;
            bloom.threshold.value = Mathf.Lerp(baseBloomThreshold, feverBloomThreshold, t);
        }
    }

    private void OnEnable()
    {
        elapsed = 0f;
        isFever = false;

        if (videoPlayer != null && clips != null && clips.Length > 0 && clips[0] != null)
        {
            currentIndex = 0;
            PlayClip(clips[currentIndex], 0);
        }
    }

    private void Update()
    {
        // 게임 오버로 일시정지된 동안에는 배경을 바꾸지 않음
        if (videoPlayer == null || Time.timeScale == 0f)
        {
            return;
        }

        UpdateFever();
        UpdateBrightness();
        WatchForStall();
        if (isFever)
        {
            return;
        }

        if (clips == null || clips.Length < 2 || switchInterval <= 0f)
        {
            return;
        }

        elapsed += Time.deltaTime;
        if (elapsed < switchInterval)
        {
            return;
        }

        elapsed = 0f;
        currentIndex = GetNextPlayableIndex(currentIndex);
        PlayClip(clips[currentIndex], 0);
    }

    private void UpdateFever()
    {
        if (feverClip == null || ComboManager.Instance == null)
        {
            return;
        }

        bool shouldFever = ComboManager.Instance.CurrentCombo >= feverComboThreshold;
        if (shouldFever == isFever)
        {
            return;
        }

        isFever = shouldFever;
        if (isFever)
        {
            // 피버 종료 후 원래 배경을 이어서 재생하기 위해 위치 저장
            resumeTime = pendingStartTime >= 0 ? pendingStartTime : videoPlayer.time;
            PlayClip(feverClip, 0);
        }
        else if (clips != null && currentIndex < clips.Length)
        {
            PlayClip(clips[currentIndex], resumeTime);
        }
    }

    private int GetNextPlayableIndex(int startIndex)
    {
        for (int offset = 1; offset <= clips.Length; offset++)
        {
            int index = (startIndex + offset) % clips.Length;
            if (clips[index] != null)
            {
                return index;
            }
        }

        return startIndex;
    }

    private void PlayClip(VideoClip clip, double startTime)
    {
        if (clip == null)
        {
            return;
        }

        videoPlayer.Stop();
        videoPlayer.clip = clip;
        videoPlayer.isLooping = true;
        stallTimer = 0f;
        lastFrame = -1;

        if (startTime <= 0.01)
        {
            pendingStartTime = -1;
            videoPlayer.Play();
            return;
        }

        // 준비되기 전에 time 을 바꾸면 영상이 멈추는 경우가 있어 Prepare 가 끝난 뒤에 이어서 재생할 위치로 이동한다
        pendingStartTime = clip.length > 0 ? startTime % clip.length : startTime;
        videoPlayer.Prepare();
    }

    private void OnPrepared(VideoPlayer source)
    {
        if (pendingStartTime < 0)
        {
            return;
        }

        source.time = pendingStartTime;
        pendingStartTime = -1;
        source.Play();
    }

    // 영상이 재생 중인데 프레임이 한동안 넘어가지 않으면 처음부터 다시 재생한다
    private void WatchForStall()
    {
        if (pendingStartTime >= 0 || !videoPlayer.isPlaying)
        {
            stallTimer = 0f;
            return;
        }

        long frame = videoPlayer.frame;
        if (frame != lastFrame)
        {
            lastFrame = frame;
            stallTimer = 0f;
            return;
        }

        stallTimer += Time.unscaledDeltaTime;
        if (stallTimer >= stallRestartSeconds)
        {
            PlayClip(videoPlayer.clip, 0);
        }
    }
}
