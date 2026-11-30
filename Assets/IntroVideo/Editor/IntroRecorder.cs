using System;
using System.IO;
using UnityEditor;
using UnityEngine;
#if INTRO_RECORDER
using UnityEditor.Recorder;
using UnityEditor.Recorder.Encoder;
using UnityEditor.Recorder.Input;
#endif

namespace IntroVideo
{
    // Tools > Intro Video 메뉴.
    //  Alt+R : 녹화 시작/정지 (1인칭 + 3인칭 두 파일을 동시에 녹화, 소리는 1인칭 파일에 포함)
    //  Alt+V : Game 뷰 미리보기 1인칭 <-> 3인칭
    //  Alt+1~4 : 3인칭 앵글 고정 (뒤 / 오른쪽 45도 / 위 / 왼쪽 45도). Alt+0 : 자동 순환으로 복귀
    // 결과물: 프로젝트 폴더/IntroVideo/Recordings/Take_날짜시간_FirstPerson.mp4, _Cinematic.mp4
    [InitializeOnLoad]
    public static class IntroRecorder
    {
        const string EnabledKey = "IntroVideo.SpectatorEnabled";
        const string Root = "Tools/Intro Video/";

        static IntroRecorder()
        {
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        static bool SpectatorEnabled
        {
            get => EditorPrefs.GetBool(EnabledKey, true);
            set => EditorPrefs.SetBool(EnabledKey, value);
        }

        public static string OutputFolder =>
            Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "IntroVideo", "Recordings");

        static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode && SpectatorEnabled) IntroSpectatorRig.Ensure();
            if (state == PlayModeStateChange.ExitingPlayMode) Stop();
        }

        [MenuItem(Root + "녹화 카메라 사용", false, 0)]
        static void ToggleSpectator()
        {
            SpectatorEnabled = !SpectatorEnabled;
            if (!Application.isPlaying) return;
            if (SpectatorEnabled) IntroSpectatorRig.Ensure();
            else { Stop(); IntroSpectatorRig.Remove(); }
        }

        [MenuItem(Root + "녹화 카메라 사용", true)]
        static bool ToggleSpectatorValidate()
        {
            Menu.SetChecked(Root + "녹화 카메라 사용", SpectatorEnabled);
            return true;
        }

        [MenuItem(Root + "녹화 시작 · 정지 &r", false, 20)]
        static void ToggleRecording()
        {
            if (IsRecording) Stop();
            else Start();
        }

        [MenuItem(Root + "녹화 시작 · 정지 &r", true)]
        static bool ToggleRecordingValidate() => Application.isPlaying;

        [MenuItem(Root + "미리보기 1인칭 ↔ 3인칭 &v", false, 40)]
        static void TogglePreview() => IntroSpectatorRig.PreviewCinematic = !IntroSpectatorRig.PreviewCinematic;

        [MenuItem(Root + "3인칭 앵글/자동 순환 &0", false, 59)] static void ShotAuto() { IntroSpectatorRig.AutoCycle = true; IntroSpectatorRig.PreviewCinematic = true; }
        [MenuItem(Root + "3인칭 앵글/뒤 &1", false, 60)] static void ShotBehind() => SetShot(IntroSpectatorRig.CineShot.Behind);
        [MenuItem(Root + "3인칭 앵글/오른쪽 45도 &2", false, 61)] static void ShotRight() => SetShot(IntroSpectatorRig.CineShot.RightQuarter);
        [MenuItem(Root + "3인칭 앵글/위 (탑뷰) &3", false, 62)] static void ShotTop() => SetShot(IntroSpectatorRig.CineShot.TopDown);
        [MenuItem(Root + "3인칭 앵글/왼쪽 45도 &4", false, 63)] static void ShotLeft() => SetShot(IntroSpectatorRig.CineShot.LeftQuarter);

        static void SetShot(IntroSpectatorRig.CineShot shot)
        {
            IntroSpectatorRig.AutoCycle = false;
            IntroSpectatorRig.Shot = shot;
            IntroSpectatorRig.PreviewCinematic = true;
        }

        [MenuItem(Root + "녹화 폴더 열기", false, 80)]
        static void OpenFolder()
        {
            Directory.CreateDirectory(OutputFolder);
            EditorUtility.RevealInFinder(OutputFolder + Path.DirectorySeparatorChar);
        }

        static bool IsRecording => IntroSpectatorRig.IsRecording;

#if INTRO_RECORDER
        static RecorderController controller;

        static void Start()
        {
            IntroSpectatorRig.Ensure();
            var rig = IntroSpectatorRig.Instance;
            if (rig == null || rig.FirstPersonTexture == null)
            {
                Debug.LogWarning("[IntroRecorder] 녹화 카메라가 아직 준비되지 않았습니다. 잠시 후 다시 시도하세요.");
                return;
            }

            Directory.CreateDirectory(OutputFolder);
            string take = "Take_" + DateTime.Now.ToString("MMdd_HHmmss");

            var settings = ScriptableObject.CreateInstance<RecorderControllerSettings>();
            settings.AddRecorderSettings(CreateMovie(take + "_FirstPerson", rig.FirstPersonTexture, audio: true));
            settings.AddRecorderSettings(CreateMovie(take + "_Cinematic", rig.CinematicTexture, audio: false));
            settings.SetRecordModeToManual();
            // VR 은 실제 시간으로 돌아가야 음악·노트 싱크가 맞으므로 가변 프레임레이트로 녹화한다
            settings.FrameRatePlayback = FrameRatePlayback.Variable;
            settings.FrameRate = 60f;
            settings.CapFrameRate = false;

            controller = new RecorderController(settings);
            controller.PrepareRecording();
            if (!controller.StartRecording())
            {
                Debug.LogError("[IntroRecorder] 녹화를 시작하지 못했습니다. Console 의 Recorder 오류를 확인하세요.");
                controller = null;
                return;
            }

            IntroSpectatorRig.IsRecording = true;
            Debug.Log($"[IntroRecorder] ● 녹화 시작: {take}  (Alt+R 로 정지)");
        }

        static MovieRecorderSettings CreateMovie(string fileName, RenderTexture source, bool audio)
        {
            var movie = ScriptableObject.CreateInstance<MovieRecorderSettings>();
            movie.name = fileName;
            movie.Enabled = true;
            movie.EncoderSettings = new CoreEncoderSettings
            {
                Codec = CoreEncoderSettings.OutputCodec.MP4,
                EncodingQuality = CoreEncoderSettings.VideoEncodingQuality.High,
            };
            movie.ImageInputSettings = new RenderTextureInputSettings
            {
                RenderTexture = source,
                FlipFinalOutput = false,
            };
            movie.CaptureAudio = audio;
            movie.OutputFile = Path.Combine(OutputFolder, fileName).Replace('\\', '/');
            return movie;
        }

        static void Stop()
        {
            if (controller == null) { IntroSpectatorRig.IsRecording = false; return; }
            controller.StopRecording();
            controller = null;
            IntroSpectatorRig.IsRecording = false;
            Debug.Log($"[IntroRecorder] ■ 녹화 저장 완료: {OutputFolder}");
        }
#else
        static void Start() =>
            Debug.LogError("[IntroRecorder] Unity Recorder 패키지(com.unity.recorder)가 설치되어 있지 않습니다.");

        static void Stop() => IntroSpectatorRig.IsRecording = false;
#endif
    }
}
