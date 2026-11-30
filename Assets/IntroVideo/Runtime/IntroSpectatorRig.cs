#if UNITY_EDITOR
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace IntroVideo
{
    // 소개 영상 녹화용 카메라 2대를 만든다 (에디터 전용, 빌드에는 포함되지 않음).
    //  - FirstPerson : 헤드셋 시점을 부드럽게 따라가는 1인칭 카메라 (머리 흔들림·기울기 제거)
    //  - Cinematic   : 플레이어 주변에서 찍는 3인칭 카메라. 기본은 일정 간격으로 앵글을 자동 순환하고,
    //                  Tools > Intro Video 메뉴(Alt+1~4)로 직접 고르면 자동 순환이 꺼진다.
    // 두 카메라는 각자 1920x1080 RenderTexture 로 렌더링되고, IntroRecorder 가 이를 MP4 로 녹화한다.
    public class IntroSpectatorRig : MonoBehaviour
    {
        public enum CineShot { Behind, RightQuarter, TopDown, LeftQuarter }

        public static IntroSpectatorRig Instance { get; private set; }

        public const int Width = 1920;
        public const int Height = 1080;

        public RenderTexture FirstPersonTexture { get; private set; }
        public RenderTexture CinematicTexture { get; private set; }

        // 게임 화면(Game 뷰)에 어떤 카메라를 보여줄지. 녹화 결과와는 무관하다.
        public static bool PreviewCinematic;
        public static CineShot Shot = CineShot.Behind;
        public static bool AutoCycle = true;

        [Header("1인칭")]
        public float firstPersonFov = 80f;
        [Tooltip("값이 클수록 헤드셋을 빠르게 따라간다")] public float positionFollow = 12f;
        public float rotationFollow = 5f;
        public bool removeRoll = true;
        [Tooltip("머리 뒤/위로 카메라를 살짝 빼서 세이버가 화면을 덮지 않게 한다 (m)")]
        public float pullBack = 0.18f;
        public float raise = 0.06f;

        [Header("3인칭")]
        public float cinematicFov = 55f;
        public float shotBlend = 2.5f;
        [Tooltip("자동 앵글 순환 간격(초). 120 BPM 기준 8초 = 4마디")]
        public float autoCycleSeconds = 8f;
        [Tooltip("각 앵글에서 카메라가 천천히 흐르는 정도 (m)")]
        public float drift = 0.35f;

        Camera firstPersonCam;
        Camera cinematicCam;
        XROrigin origin;
        Camera head;
        Vector3 playForward = Vector3.forward;
        Vector3 playCenter;
        float shotTimer;

        public static void Ensure()
        {
            if (Instance != null) return;
            new GameObject("[IntroSpectatorRig]").AddComponent<IntroSpectatorRig>();
        }

        public static void Remove()
        {
            if (Instance != null) Destroy(Instance.gameObject);
        }

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);

            FirstPersonTexture = CreateTexture("IntroRT_FirstPerson");
            CinematicTexture = CreateTexture("IntroRT_Cinematic");
            firstPersonCam = CreateCamera("FirstPersonCam", FirstPersonTexture, firstPersonFov);
            cinematicCam = CreateCamera("CinematicCam", CinematicTexture, cinematicFov);

            SceneManager.sceneLoaded += OnSceneLoaded;
            Bind(snap: true);
        }

        void OnDestroy()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (FirstPersonTexture != null) FirstPersonTexture.Release();
            if (CinematicTexture != null) CinematicTexture.Release();
            if (Instance == this) Instance = null;
        }

        void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Bind(snap: true);

        static RenderTexture CreateTexture(string name)
        {
            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32) { name = name, antiAliasing = 4 };
            rt.Create();
            return rt;
        }

        Camera CreateCamera(string name, RenderTexture target, float fov)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var cam = go.AddComponent<Camera>();
            cam.stereoTargetEye = StereoTargetEyeMask.None; // 헤드셋으로 출력하지 않음
            cam.targetTexture = target;
            cam.fieldOfView = fov;
            go.AddComponent<UniversalAdditionalCameraData>();
            return cam;
        }

        void Bind(bool snap)
        {
            origin = FindAnyObjectByType<XROrigin>();
            head = origin != null ? origin.Camera : Camera.main;
            if (origin != null)
            {
                // 씬에 배치된 XR Origin 의 정면 = 노트가 날아오는 방향의 반대 (PlayerForwardAligner 와 같은 기준)
                var f = Vector3.ProjectOnPlane(origin.transform.forward, Vector3.up);
                playForward = f.sqrMagnitude > 0.001f ? f.normalized : Vector3.forward;
                playCenter = origin.transform.position;
            }
            if (head != null)
            {
                CopyLook(head, firstPersonCam);
                CopyLook(head, cinematicCam);
            }
            if (snap) Snap();
        }

        // 바닥 네온·블룸 같은 연출이 똑같이 보이도록 헤드셋 카메라의 렌더 설정을 복사
        static void CopyLook(Camera src, Camera dst)
        {
            dst.clearFlags = src.clearFlags;
            dst.backgroundColor = src.backgroundColor;
            dst.cullingMask = src.cullingMask;
            dst.nearClipPlane = Mathf.Min(src.nearClipPlane, 0.05f);
            dst.farClipPlane = src.farClipPlane;
            var s = src.GetUniversalAdditionalCameraData();
            var d = dst.GetUniversalAdditionalCameraData();
            if (s == null || d == null) return;
            d.renderPostProcessing = s.renderPostProcessing;
            d.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            d.volumeLayerMask = s.volumeLayerMask;
            d.SetRenderer(0);
        }

        void Snap()
        {
            if (head == null) return;
            firstPersonCam.transform.SetPositionAndRotation(FirstPersonTarget(), LevelRotation(head.transform.rotation));
            GetShotPose(out var p, out var r);
            cinematicCam.transform.SetPositionAndRotation(p, r);
        }

        void LateUpdate()
        {
            if (head == null || !head.isActiveAndEnabled) { Bind(snap: true); if (head == null) return; }

            float dt = Time.unscaledDeltaTime;
            var fp = firstPersonCam.transform;
            fp.position = Vector3.Lerp(fp.position, FirstPersonTarget(), 1f - Mathf.Exp(-positionFollow * dt));
            fp.rotation = Quaternion.Slerp(fp.rotation, LevelRotation(head.transform.rotation), 1f - Mathf.Exp(-rotationFollow * dt));

            if (AutoCycle && autoCycleSeconds > 0f)
            {
                shotTimer += dt;
                if (shotTimer >= autoCycleSeconds)
                {
                    shotTimer = 0f;
                    Shot = (CineShot)(((int)Shot + 1) % 4);
                }
            }
            firstPersonCam.fieldOfView = firstPersonFov;

            GetShotPose(out var cp, out var cr);
            float k = 1f - Mathf.Exp(-shotBlend * dt);
            var ct = cinematicCam.transform;
            ct.position = Vector3.Lerp(ct.position, cp, k);
            ct.rotation = Quaternion.Slerp(ct.rotation, cr, k);
            cinematicCam.fieldOfView = cinematicFov;
        }

        Vector3 FirstPersonTarget()
        {
            var f = Vector3.ProjectOnPlane(head.transform.forward, Vector3.up);
            if (f.sqrMagnitude < 0.001f) f = playForward;
            return head.transform.position - f.normalized * pullBack + Vector3.up * raise;
        }

        Quaternion LevelRotation(Quaternion q)
        {
            if (!removeRoll) return q;
            var f = q * Vector3.forward;
            return Quaternion.LookRotation(f, Vector3.up);
        }

        // 플레이 영역 기준 고정 앵글. 플레이어 머리 높이를 따라 살짝 위아래로 움직인다.
        void GetShotPose(out Vector3 pos, out Quaternion rot)
        {
            var headPos = head.transform.position;
            var center = new Vector3(headPos.x, playCenter.y, headPos.z);
            var fwd = playForward;
            var right = Vector3.Cross(Vector3.up, fwd);
            // 헤드셋 트래킹 전(바닥에 놓인 상태)에도 앵글이 무너지지 않도록 최소 눈높이를 둔다
            float eye = Mathf.Max(headPos.y - playCenter.y, 1.4f);
            Vector3 target;
            // 각 앵글에서 좌우로 천천히 흐르게 해서 정지 화면처럼 보이지 않게 한다
            float sway = Mathf.Sin(Time.unscaledTime * 0.35f) * drift;
            switch (Shot)
            {
                case CineShot.RightQuarter:
                case CineShot.LeftQuarter:
                {
                    // 플레이어 앞 대각선에서 뒤돌아본다: 노트가 카메라 옆을 지나 세이버에 베이는 장면.
                    // 레인 터널이 좁아서 옆으로 너무 빼면 벽 밖으로 나가므로 0.75m 안쪽에 둔다
                    float side = Shot == CineShot.RightQuarter ? 1f : -1f;
                    pos = center + right * (side * 0.75f) + fwd * (1.9f + sway * 0.5f) + Vector3.up * (eye + 0.2f);
                    target = center + right * (side * -0.1f) + Vector3.up * (eye * 0.72f);
                    break;
                }
                case CineShot.TopDown:
                    pos = center - fwd * 1.2f + right * sway + Vector3.up * 5.5f;
                    target = center + fwd * 3f;
                    break;
                default: // Behind: 어깨 뒤 높은 곳에서 레인 전체와 세이버를 내려다본다
                    pos = center - fwd * 1.5f + right * (0.35f + sway) + Vector3.up * (eye + 0.75f);
                    target = center + fwd * 4f + Vector3.up * (eye * 0.55f);
                    break;
            }
            rot = Quaternion.LookRotation(target - pos, Vector3.up);
        }

        // 에디터 Game 뷰에 녹화 화면을 그대로 보여준다 (헤드셋 화면에는 영향 없음)
        void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            var tex = PreviewCinematic ? CinematicTexture : FirstPersonTexture;
            float w = Screen.width, h = Screen.height;
            float tw = Mathf.Min(w, h * Width / (float)Height), th = tw * Height / Width;
            GUI.DrawTexture(new Rect((w - tw) * 0.5f, (h - th) * 0.5f, tw, th), tex, ScaleMode.ScaleToFit, false);
            string label = (PreviewCinematic ? $"3인칭 ({Shot}{(AutoCycle ? ", 자동" : "")})" : "1인칭") + (IsRecording ? "   ● REC" : "");
            GUI.Label(new Rect(12, 8, 400, 24), label);
        }

        public static bool IsRecording;
    }
}
#endif
