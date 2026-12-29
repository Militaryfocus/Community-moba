using System;
using System.Collections.Generic;
using Rubezh.Simulation;
using UnityEngine;

namespace Rubezh.Preview
{
    public sealed class CombatAudioPlayer : MonoBehaviour
    {
        [Serializable] private sealed class Settings
        {
            public int polyphony = 5, max_notices = 4;
            public float fx_db = -10f, notice_db = -5f, notice_seconds = 1.35f, audible_damage = 3f;
        }

        public TextAsset settingsJson;
        public AudioClip[] originalClips;
        private readonly Dictionary<string, AudioClip> bank = new Dictionary<string, AudioClip>(StringComparer.Ordinal);
        private readonly Queue<AudioClip> notices = new Queue<AudioClip>();
        private AudioSource[] voices;
        private AudioSource noticeVoice;
        private CombatSoundEvents events;
        private Action<string, bool> dispatch;
        private int nextVoice, queueLimit;
        private float nextNotice, noticeGap;
        private bool paused;
        private const float BattleAudibleRadius = 17f;

        private Settings PrepareBank()
        {
            if (settingsJson == null || originalClips == null) return null;
            var settings = JsonUtility.FromJson<Settings>(settingsJson.text);
            if (settings == null) return null;
            if (voices == null)
            {
                foreach (var clip in originalClips)
                    if (clip != null) bank[clip.name] = clip;
                voices = new AudioSource[Mathf.Clamp(settings.polyphony, 1, 16)];
                for (var i = 0; i < voices.Length; i++) voices[i] = MakeSource(settings.fx_db);
                noticeVoice = MakeSource(settings.notice_db);
                dispatch = PlayCue;
            }
            queueLimit = Mathf.Clamp(settings.max_notices, 1, 8);
            noticeGap = Mathf.Max(.2f, settings.notice_seconds);
            Clear();
            paused=false;
            return settings;
        }

        public void Begin(OfflineSkirmish match, int localPlayer, string[] heroes)
        {
            var settings=PrepareBank();if(settings==null)return;
            events = new CombatSoundEvents(match, localPlayer, heroes,
                Mathf.Max(0f, settings.audible_damage), BattleAudibleRadius);
        }

        public void BeginProjected(){PrepareBank();events=null;}
        public void PlayProjectedCue(string key)
        {
            if(voices!=null&&!paused&&bank.ContainsKey(key))PlayCue(key,false);
        }

        // Advance the same event cursors during a replay jump, but never
        // queue audio from inside the skipped segment for later playback.
        private static readonly Action<string,bool> SilentCue=(key,announcement)=>{};
        internal void SkipToPresent()
        {
            if(events==null)return;
            Clear();
            events.AfterTick(SilentCue);
        }

        public void ReadConfirmedTick(){if(!paused)events?.AfterTick(dispatch);}
        public void SetListener(int index)=>events?.SetListener(index);
        public void SetPlaybackPaused(bool value)
        {
            if(paused==value)return;
            paused=value;
            if(voices==null)return;
            foreach(var voice in voices)if(paused)voice.Pause();else voice.UnPause();
            if(paused)noticeVoice.Pause();else noticeVoice.UnPause();
        }

        private AudioSource MakeSource(float db)
        {
            var source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.spatialBlend = 0f;
            source.volume = Mathf.Clamp01(Mathf.Pow(10f, db / 20f));
            return source;
        }

        private void Update()
        {
            if (paused || noticeVoice == null || notices.Count == 0 || noticeVoice.isPlaying ||
                Time.unscaledTime < nextNotice) return;
            noticeVoice.clip = notices.Dequeue();
            noticeVoice.Play();
            nextNotice = Time.unscaledTime + noticeGap;
        }

        private void Clear()
        {
            notices.Clear();
            nextNotice = 0f;
            noticeVoice.Stop();
            foreach (var voice in voices) voice.Stop();
        }

        private void PlayCue(string key, bool announcement)
        {
            if (key.Length == 0 || key == "RESULT_WIN" || key == "RESULT_LOSE")
            {
                Clear();
                if (bank.TryGetValue(key, out var end))
                {
                    noticeVoice.clip = end;
                    noticeVoice.Play();
                }
                return;
            }
            if (!bank.TryGetValue(key, out var clip)) return;
            if (announcement)
            {
                if (notices.Count >= queueLimit) notices.Dequeue();
                notices.Enqueue(clip);
                return;
            }
            var voice = voices[nextVoice];
            nextVoice = (nextVoice + 1) % voices.Length;
            voice.clip = clip;
            voice.Play();
        }
    }
}
