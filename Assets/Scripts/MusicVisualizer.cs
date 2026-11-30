using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.Rendering;

// 노트 레인 양옆에 음악 스펙트럼 막대를 세우는 비주얼라이저.
// 왼쪽은 빨강, 오른쪽은 파랑. 킥(저음)마다 바닥 라인이 번쩍이고, 피버 때는 더 높고 밝아진다.
// 게임 오버로 timeScale 이 0 이 되면 그 자리에서 멈춘다.
[DisallowMultipleComponent]
public class MusicVisualizer : MonoBehaviour
{
    [Header("Source")]
    [Tooltip("비워 두면 씬의 Spawner 가 쓰는 AudioSource 를 사용")]
    [SerializeField] private AudioSource audioSource;
    [Tooltip("레인 방향의 기준. 비워 두면 씬의 Spawner 를 사용")]
    [SerializeField] private Transform laneReference;

    [Header("Layout")]
    [SerializeField, Range(4, 64)] private int barsPerSide = 16;
    [Tooltip("레인 중심에서 막대까지의 좌우 거리 (노트 격자 폭은 약 ±0.9m)")]
    [SerializeField] private float sideOffset = 1.6f;
    [Tooltip("플레이어 앞 몇 m 부터 막대를 놓을지")]
    [SerializeField] private float nearDistance = 1.5f;
    [Tooltip("플레이어 앞 몇 m 까지 막대를 놓을지")]
    [SerializeField] private float farDistance = 14f;
    [SerializeField] private float barWidth = 0.12f;
    [SerializeField] private float minHeight = 0.05f;
    [SerializeField] private float maxHeight = 2.2f;

    [Header("Spectrum")]
    [SerializeField] private float minFrequency = 40f;
    [SerializeField] private float maxFrequency = 12000f;
    [Tooltip("막대 높이 감도")]
    [SerializeField] private float sensitivity = 18f;
    [Tooltip("높은 주파수일수록 작게 나오므로 보정")]
    [SerializeField] private float highFrequencyBoost = 2.5f;
    [SerializeField] private float riseSpeed = 18f;
    [SerializeField] private float fallSpeed = 4f;

    [Header("Colors (HDR)")]
    [Tooltip("막대와 바닥 라인에 쓸 머티리얼 원본 (URP Unlit 권장). 빌드에서 셰이더가 빠지지 않도록 에셋으로 지정")]
    [SerializeField] private Material barMaterial;
    [SerializeField, ColorUsage(false, true)] private Color leftColor = new Color(2.5f, 0.15f, 0.25f, 1f);
    [SerializeField, ColorUsage(false, true)] private Color rightColor = new Color(0.1f, 0.9f, 3f, 1f);
    [SerializeField, Range(0f, 1f)] private float baseBrightness = 0.55f;

    [Header("Kick Pulse")]
    [SerializeField] private float kickMaxFrequency = 150f;
    [Tooltip("평균 저음 대비 몇 배가 넘으면 킥으로 볼지")]
    [SerializeField] private float kickThreshold = 1.45f;
    [SerializeField] private float kickCooldown = 0.18f;
    [SerializeField] private float pulseDecay = 5f;
    [SerializeField] private float floorLineWidth = 0.05f;

    [Header("Fever")]
    [SerializeField] private int feverComboThreshold = 10;
    [SerializeField] private float feverHeightMultiplier = 1.35f;
    [SerializeField, ColorUsage(false, true)] private Color feverTint = new Color(3f, 2.2f, 0.6f, 1f);
    [SerializeField, Range(0f, 1f)] private float feverTintAmount = 0.45f;
    [SerializeField] private float feverBlendSpeed = 3f;

    const int SpectrumSize = 512;

    readonly float[] spectrum = new float[SpectrumSize];
    int[] bandStart;
    int[] bandEnd;
    float[] levels;

    Transform[] leftBars;
    Transform[] rightBars;
    Material leftMaterial;
    Material rightMaterial;
    LineRenderer leftLine;
    LineRenderer rightLine;

    float bassAverage;
    float lastKickTime = -10f;
    float pulse;
    float feverBlend;

    XROrigin origin;
    Vector3 laidOutAt = new Vector3(float.NaN, 0f, 0f);

    void Start()
    {
        var spawner = FindAnyObjectByType<Spawner>();
        if (audioSource == null && spawner != null) audioSource = spawner.audioSource;
        if (laneReference == null && spawner != null) laneReference = spawner.transform;
        origin = FindAnyObjectByType<XROrigin>();

        if (audioSource == null)
        {
            Debug.LogWarning("[MusicVisualizer] No AudioSource found, visualizer disabled.");
            enabled = false;
            return;
        }

        BuildBands();
        BuildBars();
        LayOut();
    }

    void OnDestroy()
    {
        if (leftMaterial != null) Destroy(leftMaterial);
        if (rightMaterial != null) Destroy(rightMaterial);
    }

    void Update()
    {
        // 게임 오버로 멈추면 막대도 그 자리에서 멈춘다
        if (Time.timeScale == 0f) return;

        // XR Origin 이 트래킹 정렬로 옮겨지면 막대도 따라 옮긴다
        if (PlayerPosition() is Vector3 p && (float.IsNaN(laidOutAt.x) || (p - laidOutAt).sqrMagnitude > 0.0025f))
        {
            LayOut();
        }

        float dt = Time.deltaTime;

        if (audioSource.isPlaying)
        {
            audioSource.GetSpectrumData(spectrum, 0, FFTWindow.BlackmanHarris);
        }
        else
        {
            System.Array.Clear(spectrum, 0, spectrum.Length);
        }

        UpdateKick(dt);
        UpdateFever(dt);

        float heightScale = Mathf.Lerp(1f, feverHeightMultiplier, feverBlend);
        for (int i = 0; i < barsPerSide; i++)
        {
            float target = BandValue(i);
            float speed = target > levels[i] ? riseSpeed : fallSpeed;
            levels[i] = Mathf.MoveTowards(levels[i], target, speed * dt);

            float h = Mathf.Lerp(minHeight, maxHeight, levels[i]) * heightScale;
            SetBarHeight(leftBars[i], h);
            SetBarHeight(rightBars[i], h);
        }

        float brightness = Mathf.Clamp01(baseBrightness + pulse * (1f - baseBrightness));
        ApplyColor(leftMaterial, leftLine, leftColor, brightness);
        ApplyColor(rightMaterial, rightLine, rightColor, brightness);
    }

    // ---- 분석 ----

    // 막대마다 로그 간격의 주파수 구간을 배정한다
    void BuildBands()
    {
        bandStart = new int[barsPerSide];
        bandEnd = new int[barsPerSide];
        levels = new float[barsPerSide];

        float binHz = AudioSettings.outputSampleRate * 0.5f / SpectrumSize;
        float logMin = Mathf.Log(minFrequency), logMax = Mathf.Log(maxFrequency);

        for (int i = 0; i < barsPerSide; i++)
        {
            float f0 = Mathf.Exp(Mathf.Lerp(logMin, logMax, i / (float)barsPerSide));
            float f1 = Mathf.Exp(Mathf.Lerp(logMin, logMax, (i + 1) / (float)barsPerSide));
            bandStart[i] = Mathf.Clamp(Mathf.FloorToInt(f0 / binHz), 0, SpectrumSize - 1);
            bandEnd[i] = Mathf.Clamp(Mathf.CeilToInt(f1 / binHz), bandStart[i] + 1, SpectrumSize);
        }
    }

    float BandValue(int band)
    {
        float sum = 0f;
        for (int b = bandStart[band]; b < bandEnd[band]; b++) sum += spectrum[b];
        float avg = sum / (bandEnd[band] - bandStart[band]);

        float boost = Mathf.Lerp(1f, highFrequencyBoost, band / (float)(barsPerSide - 1));
        // 제곱근으로 작은 소리도 보이게 펼친다
        return Mathf.Clamp01(Mathf.Sqrt(avg * sensitivity * boost));
    }

    void UpdateKick(float dt)
    {
        float binHz = AudioSettings.outputSampleRate * 0.5f / SpectrumSize;
        int end = Mathf.Clamp(Mathf.CeilToInt(kickMaxFrequency / binHz), 1, SpectrumSize);
        float bass = 0f;
        for (int b = 0; b < end; b++) bass += spectrum[b];

        bool kick = bassAverage > 0.0001f
                    && bass > bassAverage * kickThreshold
                    && Time.time - lastKickTime > kickCooldown;
        if (kick)
        {
            lastKickTime = Time.time;
            pulse = 1f;
        }

        // 최근 약 1초간의 평균 저음
        bassAverage = Mathf.Lerp(bassAverage, bass, 1f - Mathf.Exp(-dt));
        pulse = Mathf.MoveTowards(pulse, 0f, pulseDecay * dt);
    }

    void UpdateFever(float dt)
    {
        bool fever = ComboManager.Instance != null && ComboManager.Instance.CurrentCombo >= feverComboThreshold;
        feverBlend = Mathf.MoveTowards(feverBlend, fever ? 1f : 0f, feverBlendSpeed * dt);
    }

    // ---- 표시 ----

    void BuildBars()
    {
        leftMaterial = CreateMaterial("Visualizer Left");
        rightMaterial = CreateMaterial("Visualizer Right");

        leftBars = new Transform[barsPerSide];
        rightBars = new Transform[barsPerSide];
        for (int i = 0; i < barsPerSide; i++)
        {
            leftBars[i] = CreateBar($"Left Bar {i}", leftMaterial);
            rightBars[i] = CreateBar($"Right Bar {i}", rightMaterial);
        }

        leftLine = CreateFloorLine("Left Floor Line", leftMaterial);
        rightLine = CreateFloorLine("Right Floor Line", rightMaterial);
    }

    Transform CreateBar(string barName, Material material)
    {
        var bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
        bar.name = barName;
        Destroy(bar.GetComponent<Collider>()); // 검의 레이캐스트에 걸리지 않게
        bar.transform.SetParent(transform, false);

        var r = bar.GetComponent<MeshRenderer>();
        r.sharedMaterial = material;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        r.lightProbeUsage = LightProbeUsage.Off;
        r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        return bar.transform;
    }

    LineRenderer CreateFloorLine(string lineName, Material material)
    {
        var go = new GameObject(lineName);
        go.transform.SetParent(transform, false);
        var line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.positionCount = 2;
        line.widthMultiplier = floorLineWidth;
        line.shadowCastingMode = ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.sharedMaterial = material;
        return line;
    }

    Material CreateMaterial(string materialName)
    {
        if (barMaterial != null) return new Material(barMaterial) { name = materialName };

        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Unlit/Color");
        return new Material(shader) { name = materialName };
    }

    void LayOut()
    {
        Vector3 playerPos = PlayerPosition() ?? Vector3.zero;
        laidOutAt = playerPos;

        // Spawner 와 같은 방식으로 레인 방향을 구한다 (스포너의 forward 가 플레이어 쪽)
        Vector3 towardPlayer = laneReference != null
            ? Vector3.ProjectOnPlane(laneReference.forward, Vector3.up).normalized
            : Vector3.back;
        if (towardPlayer.sqrMagnitude < 0.001f) towardPlayer = Vector3.back;
        Vector3 forward = -towardPlayer;
        Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;

        Quaternion rotation = Quaternion.LookRotation(forward, Vector3.up);
        float step = barsPerSide > 1 ? (farDistance - nearDistance) / (barsPerSide - 1) : 0f;

        for (int i = 0; i < barsPerSide; i++)
        {
            Vector3 along = playerPos + forward * (nearDistance + step * i);
            PlaceBar(leftBars[i], along - right * sideOffset, rotation);
            PlaceBar(rightBars[i], along + right * sideOffset, rotation);
        }

        Vector3 lift = Vector3.up * 0.01f;
        Vector3 near = playerPos + forward * nearDistance + lift;
        Vector3 far = playerPos + forward * farDistance + lift;
        float lineInset = sideOffset - barWidth;
        leftLine.SetPosition(0, near - right * lineInset);
        leftLine.SetPosition(1, far - right * lineInset);
        rightLine.SetPosition(0, near + right * lineInset);
        rightLine.SetPosition(1, far + right * lineInset);
    }

    void PlaceBar(Transform bar, Vector3 floorPos, Quaternion rotation)
    {
        bar.SetPositionAndRotation(floorPos, rotation);
        SetBarHeight(bar, minHeight);
    }

    void SetBarHeight(Transform bar, float height)
    {
        // 바닥에서 위로 자라도록 중심을 높이의 절반만큼 올린다
        Vector3 p = bar.position;
        p.y = laidOutAt.y + height * 0.5f;
        bar.position = p;
        bar.localScale = new Vector3(barWidth, height, barWidth);
    }

    void ApplyColor(Material material, LineRenderer line, Color sideColor, float brightness)
    {
        Color c = Color.Lerp(sideColor, feverTint, feverTintAmount * feverBlend) * brightness;
        c.a = 1f;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", c);
        if (material.HasProperty("_Color")) material.SetColor("_Color", c);

        // 바닥 라인은 킥 때만 두꺼워지며 번쩍인다
        line.widthMultiplier = floorLineWidth * (1f + pulse * 1.5f);
    }

    Vector3? PlayerPosition()
    {
        if (origin != null) return origin.transform.position;
        Camera cam = Camera.main;
        if (cam != null) return new Vector3(cam.transform.position.x, 0f, cam.transform.position.z);
        return null;
    }
}
