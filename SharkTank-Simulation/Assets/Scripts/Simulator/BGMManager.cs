using UnityEngine;

namespace SharkTank.Simulator
{
    /// <summary>
    /// Plays the background tracks for player, judge, and finish turns.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BGMManager : MonoBehaviour
    {
        private enum TrackMode
        {
            Player,
            Judges,
            Finish
        }

        [Header("Background music")]
        [Tooltip("Looping background track used while the player is typing.")]
        [SerializeField] private AudioClip playerTypingTrack;
        [Tooltip("Looping background track used while the judges are speaking.")]
        [SerializeField] private AudioClip judgeSpeakingTrack;
        [Tooltip("Looping background track used while the finish screen is displayed.")]
        [SerializeField] private AudioClip finishTrack;

        [Header("Track volumes (0 = mute, 1 = full volume)")]
        [Range(0f, 1f)]
        [SerializeField] private float playerTypingVolume = 1f;
        [Range(0f, 1f)]
        [SerializeField] private float judgeSpeakingVolume = 1f;
        [Range(0f, 1f)]
        [SerializeField] private float finishVolume = 1f;

        [Header("Pause menu")]
        [Tooltip("Multiplier applied to background music while the pause menu is open.")]
        [Range(0f, 1f)]
        [SerializeField] private float pauseVolumeMultiplier = 0.65f;

        private AudioSource playerTypingSource;
        private AudioSource judgeSpeakingSource;
        private AudioSource finishSource;
        private TrackMode activeTrackMode;
        private bool isPauseMenuOpen;
        private bool playerTrackHasStarted;
        private bool judgeTrackHasStarted;
        private bool finishTrackHasStarted;

        private void Awake()
        {
            playerTypingSource = CreateMusicSource(playerTypingTrack);
            judgeSpeakingSource = CreateMusicSource(judgeSpeakingTrack);
            finishSource = CreateMusicSource(finishTrack);
            ApplyVolumes();
        }

        private void Update()
        {
            ApplyVolumes();
        }

        private void Start()
        {
            if (playerTypingTrack == null || judgeSpeakingTrack == null || finishTrack == null)
            {
                Debug.LogWarning("Assign the player, judge, and finish background music tracks on BGMManager.", this);
            }
        }

        private void OnEnable()
        {
            if (playerTrackHasStarted || judgeTrackHasStarted || finishTrackHasStarted)
            {
                SetActiveTrack(activeTrackMode);
            }
        }

        private void OnDisable()
        {
            PauseMusicSource(playerTypingSource);
            PauseMusicSource(judgeSpeakingSource);
            PauseMusicSource(finishSource);
        }

        /// <summary>
        /// Resumes the player's track, preserving its playback position.
        /// </summary>
        public void PlayPlayerTrack()
        {
            SetActiveTrack(TrackMode.Player);
        }

        /// <summary>
        /// Resumes the judges' track, preserving its playback position.
        /// </summary>
        public void PlayJudgeTrack()
        {
            SetActiveTrack(TrackMode.Judges);
        }

        /// <summary>
        /// Plays the finish track until the simulator is restarted or the scene ends.
        /// </summary>
        public void PlayFinishTrack()
        {
            SetActiveTrack(TrackMode.Finish);
        }

        /// <summary>
        /// Stops and rewinds every simulator track so a restarted run begins cleanly.
        /// </summary>
        public void ResetMusic()
        {
            StopMusicSource(playerTypingSource);
            StopMusicSource(judgeSpeakingSource);
            StopMusicSource(finishSource);
            playerTrackHasStarted = false;
            judgeTrackHasStarted = false;
            finishTrackHasStarted = false;
            activeTrackMode = TrackMode.Player;
        }

        public void SetPauseMenuOpen(bool isOpen)
        {
            isPauseMenuOpen = isOpen;
            ApplyVolumes();
        }

        private AudioSource CreateMusicSource(AudioClip track)
        {
            if (track == null)
            {
                return null;
            }

            AudioSource source = gameObject.AddComponent<AudioSource>();
            source.clip = track;
            source.loop = true;
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            return source;
        }

        private void ApplyVolumes()
        {
            float pauseMultiplier = isPauseMenuOpen ? pauseVolumeMultiplier : 1f;

            if (playerTypingSource != null)
            {
                playerTypingSource.volume = playerTypingVolume * pauseMultiplier;
            }

            if (judgeSpeakingSource != null)
            {
                judgeSpeakingSource.volume = judgeSpeakingVolume * pauseMultiplier;
            }

            if (finishSource != null)
            {
                finishSource.volume = finishVolume * pauseMultiplier;
            }
        }

        private void SetActiveTrack(TrackMode mode)
        {
            activeTrackMode = mode;
            PauseMusicSource(playerTypingSource);
            PauseMusicSource(judgeSpeakingSource);
            PauseMusicSource(finishSource);

            switch (mode)
            {
                case TrackMode.Player:
                    ResumeMusicSource(playerTypingSource, ref playerTrackHasStarted);
                    break;
                case TrackMode.Judges:
                    ResumeMusicSource(judgeSpeakingSource, ref judgeTrackHasStarted);
                    break;
                case TrackMode.Finish:
                    ResumeMusicSource(finishSource, ref finishTrackHasStarted);
                    break;
            }
        }

        private static void ResumeMusicSource(AudioSource source, ref bool hasStarted)
        {
            if (source == null || source.clip == null)
            {
                return;
            }

            if (hasStarted)
            {
                if (!source.isPlaying)
                {
                    source.UnPause();
                }

                return;
            }

            source.Play();
            hasStarted = true;
        }

        private static void PauseMusicSource(AudioSource source)
        {
            if (source != null && source.isPlaying)
            {
                source.Pause();
            }
        }

        private static void StopMusicSource(AudioSource source)
        {
            if (source != null)
            {
                source.Stop();
            }
        }
    }
}
