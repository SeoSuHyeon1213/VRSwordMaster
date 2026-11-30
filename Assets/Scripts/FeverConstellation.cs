using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;

// 피버 타임에 마젠타 배경 위로 반짝이는 별과 별자리 선을 띄운다.
// 피버가 시작되면 별들이 정면 가운데에서 쏟아져 나와 양옆으로 퍼지고, 자리를 잡은 별자리부터 선이 그려진다.
// AlternatingVideoPlayer 가 같은 오브젝트에 자동으로 붙이고, 배경 전환 진행도(FeverBlend)에 맞춰 나타나고 사라진다.
// 머티리얼과 텍스처는 Resources/FeverStar, FeverConstellationLine, FeverStarGlow 를 사용한다.
public class FeverConstellation : MonoBehaviour
{
    [Header("Stars")]
    [SerializeField] private int starCount = 260;
    [SerializeField] private Vector2 radiusRange = new Vector2(38f, 55f);
    [SerializeField] private Vector2 starSizeRange = new Vector2(0.55f, 1.9f);
    [Tooltip("별 밝기 (HDR). 블룸으로 빛나도록 1 보다 크게 둔다")]
    [SerializeField, ColorUsage(false, true)] private Color starColor = new Color(3.2f, 2.8f, 3.6f, 1f);
    [Tooltip("노트가 날아오는 정면 아래쪽에는 별을 두지 않는다 (도)")]
    [SerializeField] private float laneClearAngle = 24f;

    [Header("Constellations")]
    [SerializeField] private int constellationCount = 11;
    [SerializeField] private Vector2Int starsPerConstellation = new Vector2Int(4, 7);
    [SerializeField] private float lineWidth = 0.17f;
    [SerializeField, ColorUsage(false, true)] private Color lineColor = new Color(2.6f, 1.6f, 3.0f, 1f);
    [Tooltip("별자리 하나의 선이 그려지는 시간 (초)")]
    [SerializeField] private float drawDuration = 1.2f;

    [Header("Spread")]
    [Tooltip("별이 가운데에서 나와 가장 바깥(뒤쪽)까지 퍼지는 데 걸리는 시간 (초)")]
    [SerializeField] private float spreadDuration = 1.8f;
    [Tooltip("별 하나가 가운데에서 제자리까지 날아가는 시간 (초)")]
    [SerializeField] private float travelDuration = 1.0f;
    [Tooltip("별이 쏟아져 나오는 지점 (플레이어 기준 정면 거리, 높이)")]
    [SerializeField] private Vector2 emitPoint = new Vector2(45f, 7f);

    [Header("Motion")]
    [SerializeField] private float rotationSpeed = 1.5f;

    Transform root;
    ParticleSystem stars;
    ParticleSystem.Particle[] particles;
    float[] starBaseSize;
    float[] twinklePhase;
    float[] twinkleSpeed;
    Vector3[] starFinal;
    float[] starDelay;
    readonly List<float> lineDelay = new List<float>();
    readonly List<int[]> lineStars = new List<int[]>();
    Quaternion baseRotation;

    readonly List<LineRenderer> lines = new List<LineRenderer>();
    readonly List<Vector3[]> linePoints = new List<Vector3[]>();
    Material starMaterial;
    Material lineMaterial;

    float feverStartTime = -1f;
    bool visible;

    void Start()
    {
        var starTemplate = Resources.Load<Material>("FeverStar");
        var lineTemplate = Resources.Load<Material>("FeverConstellationLine");
        if (starTemplate == null || lineTemplate == null)
        {
            Debug.LogWarning("FeverConstellation: Resources 의 FeverStar / FeverConstellationLine 머티리얼을 찾지 못했습니다.");
            enabled = false;
            return;
        }

        starMaterial = new Material(starTemplate);
        lineMaterial = new Material(lineTemplate);

        Build();
        SetVisible(false);
    }

    void OnDestroy()
    {
        if (root != null) Destroy(root.gameObject);
        if (starMaterial != null) Destroy(starMaterial);
        if (lineMaterial != null) Destroy(lineMaterial);
    }

    void Build()
    {
        // 플레이 위치와 정면은 씬에 배치된 XR Origin 기준
        var origin = FindAnyObjectByType<XROrigin>();
        Vector3 center = origin != null ? origin.transform.position : Vector3.zero;
        Vector3 forward = origin != null ? Vector3.ProjectOnPlane(origin.transform.forward, Vector3.up) : Vector3.forward;
        if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;

        root = new GameObject("FeverConstellation").transform;
        baseRotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
        root.SetPositionAndRotation(center + Vector3.up * 1.6f, baseRotation);

        // 레이아웃이 매번 같도록 고정 시드 사용
        var rng = new System.Random(20261130);
        var dirs = new List<Vector3>(starCount);
        int guard = 0;
        while (dirs.Count < starCount && guard++ < starCount * 50)
        {
            Vector3 d = RandomOnSphere(rng);
            float elevation = Mathf.Asin(d.y) * Mathf.Rad2Deg;
            if (elevation < -12f) continue;
            // 정면 레인 쪽(노트가 오는 방향)은 비워 둔다
            float toForward = Vector3.Angle(new Vector3(d.x, 0f, d.z), Vector3.forward);
            if (elevation < 22f && toForward < laneClearAngle) continue;
            dirs.Add(d);
        }

        // 별 (파티클로 그려 항상 카메라를 향하게)
        var starObj = new GameObject("Stars");
        starObj.transform.SetParent(root, false);
        stars = starObj.AddComponent<ParticleSystem>();
        stars.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = stars.main;
        main.loop = false;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.Local;
        main.maxParticles = dirs.Count;
        main.startLifetime = 1e6f;
        main.startSpeed = 0f;
        var emission = stars.emission;
        emission.enabled = false;
        var shape = stars.shape;
        shape.enabled = false;
        var renderer = starObj.GetComponent<ParticleSystemRenderer>();
        renderer.renderMode = ParticleSystemRenderMode.Billboard;
        renderer.material = starMaterial;
        renderer.maxParticleSize = 1f;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        starMaterial.SetColor("_BaseColor", starColor);

        particles = new ParticleSystem.Particle[dirs.Count];
        starBaseSize = new float[dirs.Count];
        twinklePhase = new float[dirs.Count];
        twinkleSpeed = new float[dirs.Count];
        var positions = new Vector3[dirs.Count];
        starFinal = positions;
        starDelay = new float[dirs.Count];
        for (int i = 0; i < dirs.Count; i++)
        {
            float radius = Mathf.Lerp(radiusRange.x, radiusRange.y, (float)rng.NextDouble());
            positions[i] = dirs[i] * radius;
            // 정면에서 멀수록(옆·뒤) 늦게 출발 → 가운데에서 양옆으로 퍼지는 물결
            float side = Vector3.Angle(new Vector3(dirs[i].x, 0f, dirs[i].z), Vector3.forward);
            starDelay[i] = side / 180f * spreadDuration;
            // 작은 별이 많고 큰 별은 드물게
            float s = Mathf.Pow((float)rng.NextDouble(), 2.2f);
            starBaseSize[i] = Mathf.Lerp(starSizeRange.x, starSizeRange.y, s);
            twinklePhase[i] = (float)rng.NextDouble() * Mathf.PI * 2f;
            twinkleSpeed[i] = Mathf.Lerp(1.2f, 3.5f, (float)rng.NextDouble());

            particles[i].position = positions[i];
            particles[i].startSize = starBaseSize[i];
            particles[i].startColor = Color.white;
            particles[i].remainingLifetime = 1e6f;
            particles[i].startLifetime = 1e6f;
        }
        stars.SetParticles(particles, particles.Length);

        BuildConstellations(dirs, positions, rng);
    }

    void BuildConstellations(List<Vector3> dirs, Vector3[] positions, System.Random rng)
    {
        lineMaterial.SetColor("_BaseColor", lineColor);
        var used = new HashSet<int>();

        // 별자리 중심은 위쪽과 양옆에 고르게 퍼지도록 방위각을 나눠서 고른다
        for (int c = 0; c < constellationCount; c++)
        {
            float yaw = (c + 0.5f) / constellationCount * 300f - 150f; // 정면 아래 레인을 피해 좌우·위로
            float pitch = Mathf.Lerp(12f, 58f, (float)rng.NextDouble());
            Vector3 seedDir = Quaternion.Euler(-pitch, yaw, 0f) * Vector3.forward;

            int current = Nearest(dirs, seedDir, used, 180f);
            if (current < 0) continue;

            int count = rng.Next(starsPerConstellation.x, starsPerConstellation.y + 1);
            var chain = new List<int> { current };
            used.Add(current);
            for (int k = 1; k < count; k++)
            {
                int next = Nearest(dirs, dirs[current], used, 16f);
                if (next < 0) break;
                chain.Add(next);
                used.Add(next);
                current = next;
            }
            if (chain.Count < 3) continue;

            var pts = new Vector3[chain.Count];
            for (int k = 0; k < chain.Count; k++)
            {
                pts[k] = positions[chain[k]];
                // 별자리를 이루는 별은 조금 더 크게
                starBaseSize[chain[k]] = Mathf.Max(starBaseSize[chain[k]], starSizeRange.y * 0.85f);
            }

            var lineObj = new GameObject("Constellation" + c);
            lineObj.transform.SetParent(root, false);
            var lr = lineObj.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.material = lineMaterial;
            lr.widthMultiplier = lineWidth;
            lr.numCapVertices = 2;
            lr.alignment = LineAlignment.View;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.positionCount = 0;
            lines.Add(lr);
            linePoints.Add(pts);
            lineStars.Add(chain.ToArray());
            // 별자리를 이루는 별이 모두 제자리에 도착한 뒤에 선을 긋기 시작
            float arrive = 0f;
            foreach (int idx in chain) arrive = Mathf.Max(arrive, starDelay[idx] + travelDuration);
            lineDelay.Add(arrive);
        }
    }

    static int Nearest(List<Vector3> dirs, Vector3 from, HashSet<int> used, float maxAngle)
    {
        int best = -1;
        float bestAngle = maxAngle;
        for (int i = 0; i < dirs.Count; i++)
        {
            if (used.Contains(i)) continue;
            float a = Vector3.Angle(dirs[i], from);
            if (a < bestAngle && a > 2.5f)
            {
                bestAngle = a;
                best = i;
            }
        }
        // 시작점 찾기(maxAngle 180)는 2.5도 제한 없이
        if (best < 0 && maxAngle >= 180f)
        {
            for (int i = 0; i < dirs.Count; i++)
            {
                if (used.Contains(i)) continue;
                float a = Vector3.Angle(dirs[i], from);
                if (a < bestAngle) { bestAngle = a; best = i; }
            }
        }
        return best;
    }

    static Vector3 RandomOnSphere(System.Random rng)
    {
        float z = (float)rng.NextDouble() * 2f - 1f;
        float a = (float)rng.NextDouble() * Mathf.PI * 2f;
        float r = Mathf.Sqrt(1f - z * z);
        return new Vector3(r * Mathf.Cos(a), z, r * Mathf.Sin(a));
    }

    void SetVisible(bool value)
    {
        visible = value;
        if (stars != null) stars.GetComponent<ParticleSystemRenderer>().enabled = value;
        foreach (var lr in lines) lr.enabled = value;
    }

    void LateUpdate()
    {
        if (root == null) return;

        float blend = AlternatingVideoPlayer.FeverBlend;
        if (blend <= 0.001f)
        {
            if (visible) SetVisible(false);
            feverStartTime = -1f;
            return;
        }

        if (!visible) SetVisible(true);
        if (feverStartTime < 0f)
        {
            // 매번 정면 가운데에서 나오도록 회전을 처음 방향으로 되돌린다
            feverStartTime = Time.time;
            root.rotation = baseRotation;
        }

        root.Rotate(Vector3.up, rotationSpeed * Time.deltaTime, Space.World);

        float elapsed = Time.time - feverStartTime;
        Vector3 emit = new Vector3(0f, emitPoint.y, emitPoint.x);

        // 별: 가운데에서 날아가 자리 잡은 뒤 반짝인다
        float t = Time.time;
        for (int i = 0; i < particles.Length; i++)
        {
            float travel = Mathf.Clamp01((elapsed - starDelay[i]) / travelDuration);
            float eased = 1f - Mathf.Pow(1f - travel, 3f);
            particles[i].position = Vector3.LerpUnclamped(emit, starFinal[i], eased);

            float twinkle = 0.55f + 0.45f * Mathf.Sin(t * twinkleSpeed[i] + twinklePhase[i]);
            // 날아가는 동안은 꼬리처럼 조금 크게, 도착하면 원래 크기
            float flight = travel > 0f && travel < 1f ? 1.4f : 1f;
            particles[i].startSize = starBaseSize[i] * (0.8f + 0.2f * twinkle) * flight;
            float appear = Mathf.SmoothStep(0f, 1f, travel * 2.5f);
            particles[i].startColor = new Color(1f, 1f, 1f, blend * twinkle * appear);
        }
        stars.SetParticles(particles, particles.Length);

        // 별자리 선: 별이 도착한 별자리부터(가운데 → 양옆) 그려진다
        for (int c = 0; c < lines.Count; c++)
        {
            var lr = lines[c];
            var pts = linePoints[c];
            float progress = Mathf.Clamp01((elapsed - lineDelay[c]) / drawDuration);
            float along = progress * (pts.Length - 1);
            int full = Mathf.FloorToInt(along);
            int count = Mathf.Min(full + 2, pts.Length);
            if (progress <= 0f) count = 0;

            lr.positionCount = count;
            for (int k = 0; k < count; k++)
            {
                Vector3 p = pts[k];
                if (k == count - 1 && k > full)
                {
                    p = Vector3.Lerp(pts[k - 1], pts[k], along - full);
                }
                lr.SetPosition(k, p);
            }

            float alpha = blend * 0.85f;
            lr.startColor = lr.endColor = new Color(1f, 1f, 1f, alpha);
        }
    }
}
