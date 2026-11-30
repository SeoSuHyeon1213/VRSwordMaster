using UnityEngine;

public class Cube : MonoBehaviour
{
    [SerializeField] private float missDistance = 1.5f;
    [Tooltip("노트가 날아오는 속도 (m/s). 채보 모드에서는 Spawner 가 설정")]
    public float speed = 2f;

    // 채보의 '아무 방향' 노트: 어느 방향으로 베어도 인정
    public bool AnyDirection { get; private set; }

    private bool missStarted = false;

    // 채보 노트: 프레임 시간을 누적하지 않고 곡 시각으로 위치를 직접 계산 (프레임 끊김에도 싱크 유지)
    private Spawner songClockSource;
    private Vector3 hitPosition;
    private Vector3 awayFromPlayer;
    private float hitTime;

    public void FollowSongClock(Spawner source, Vector3 hitPos, Vector3 away, float noteHitTime)
    {
        songClockSource = source;
        hitPosition = hitPos;
        awayFromPlayer = away.normalized;
        hitTime = noteHitTime;
    }

    public void SetAnyDirection(bool value)
    {
        AnyDirection = value;

        // 방향이 없는 노트는 화살표를 숨김
        foreach (Transform t in GetComponentsInChildren<Transform>(true))
        {
            if (t.name == "Arrow") t.gameObject.SetActive(!value);
        }
    }

    void Update()
    {
        if (songClockSource != null)
        {
            transform.position = hitPosition + awayFromPlayer * ((hitTime - songClockSource.SongTime) * speed);
        }
        else
        {
            transform.position += Time.deltaTime * transform.forward * -speed;
        }

        if (!missStarted)
        {
            Camera cam = Camera.main;
            if (cam != null && Vector3.Distance(transform.position, cam.transform.position) < missDistance)
            {
                missStarted = true;
                Invoke(nameof(OnMiss), 1f);
            }
        }
    }

    void OnMiss()
    {
        if (ComboManager.Instance != null) ComboManager.Instance.RegisterMiss();
        if (HealthManager.Instance != null) HealthManager.Instance.TakeDamage();
        Destroy(gameObject);
    }
}
