namespace BakAgain.Audio {
    using BakAgain.Core;
    using BakAgain.Core.Services;
    using BakAgain.ResourceManagement;
    using Cysharp.Threading.Tasks;
    using GameData.Resources.Audio;
    using JetBrains.Annotations;
    using System.Collections.Generic;
    using System.Linq;
    using UnityEngine;
    using ILogger = Microsoft.Extensions.Logging.ILogger;

    public class MidiPlaybackManager : MonoBehaviour {
        private static MidiPlaybackManager _instance;

        [SerializeField]
        private int sfxPoolSize = 2;

        [SerializeField]
        private SoundDriver soundDriver = SoundDriver.GeneralMidi;

        private MidiSynthPlayer _songPlayer;
        private readonly List<MidiSynthPlayer> _sfxPlayers = new();
        private static readonly ILogger _logger = LogManager.LoggerFactory.CreateLogger(nameof(MidiPlaybackManager));

        [CanBeNull]
        private string _currentSongId;

        // The same thing as _currentSongId, as the int the music policy speaks in. Kept in step with
        // it (set in PlaySong, cleared wherever the song stops) so a song started through the plain
        // PlaySong path — the cutscene player's, say — still counts as "what is playing" for the
        // no-restart guard in PlayTrackAsync.
        private int _currentTrack = MusicPlayback.NoTrack;

        // Counts music changes, so a change that is still loading or fading can tell that a newer
        // one has taken over and leave the music to it (forum p=51).
        private int _changeSerial;

        // The song's volume before the fade in progress began, so a fade cut short by a newer
        // change does not leave the next song quieter.
        private float? _fadeFrom;

        private IPreferencesService _preferences;

        private readonly Dictionary<string, MidiSynthPlayer> _activeSfxPlayers = new();
        private readonly HashSet<string> _loopingSfx = new();

        public static MidiPlaybackManager Instance => _instance;

        /// <summary>The track playing now, or <see cref="MusicPlayback.NoTrack"/>.</summary>
        public int CurrentTrack => _currentTrack;

        /// <summary>The song id the song player was last given, and whether it is sounding (harness).</summary>
        /// <summary>The game's song (not a listening one), playing or not.</summary>
        internal string CurrentSongId => _currentSongId;

        internal string SongPlaying => _songPlayer != null && _songPlayer.IsPlaying ? _currentSongId ?? "?" : null;

        private void Awake() {
            if (_instance && _instance != this) {
                Destroy(gameObject);

                return;
            }
            _instance = this;
            DontDestroyOnLoad(gameObject);
        }

        [VContainer.Inject]
        public void Construct(IPreferencesService preferences) {
            _preferences = preferences;
            _preferences.Changed += OnPreferencesChanged;
        }

        // When the game-music flag is cleared, silence the currently-playing song immediately —
        // faithful to audio_song_sub_1505A @ 0x1505a, which stops the current song when config.flags
        // & musicOn is clear. Turning music back on does not resume; the next PlaySong plays.
        private void OnPreferencesChanged() {
            if (_preferences != null && !_preferences.Current.GameMusic) {
                StopMusic();
            }
        }

        private void Start() {
            _songPlayer = CreatePlayer("SongPlayer");
            for (int i = 0; i < sfxPoolSize; i++) {
                _sfxPlayers.Add(CreatePlayer("SFXPlayer_" + i));
            }
            AudioLevels.Changed += ApplyLevels;
            ApplyLevels();
        }

        /// <summary>Puts the live levels on every player (TASK-1145). A song mid-fade keeps its ramp; the
        /// fade ends at the music level.</summary>
        private void ApplyLevels() {
            if (_songPlayer != null && _fadeFrom == null) _songPlayer.Volume = AudioLevels.Music;
            foreach (MidiSynthPlayer p in _sfxPlayers) p.Volume = AudioLevels.Sound;
            if (_sampleSource != null) _sampleSource.volume = AudioLevels.Sound;
        }

        internal float SongVolume => _songPlayer != null ? _songPlayer.Volume : -1f;

        internal float SampleVolume => _sampleSource != null ? _sampleSource.volume : -1f;

        internal IEnumerable<float> SfxPlayerVolumes => _sfxPlayers.Select(p => p.Volume);

        private MidiSynthPlayer CreatePlayer(string playerName) {
            var go = new GameObject(playerName);
            go.transform.SetParent(transform, false);

            return go.AddComponent<MidiSynthPlayer>();
        }

        private void OnDestroy() {
            _changeSerial++; // a fade or load still running ends here, not on the destroyed song player
            foreach (AudioClip clip in _sampleClips.Values) {
                BakAgain.Utility.UnityObjectUtil.Destroy(clip);
            }
            _sampleClips.Clear();
            AudioLevels.Changed -= ApplyLevels;
            if (_preferences != null) {
                _preferences.Changed -= OnPreferencesChanged;
            }
            if (_instance == this) {
                _instance = null;
            }
        }

        public void PlaySong(AudioResource audioResource) {
            if (audioResource == null) {
                _logger.LogWarning("PlaySong: audioResource is null.");

                return;
            }
            // Record the track BEFORE the preference gate. With music off the original still does
            // the bookkeeping — it stops, loads the chunk and stores the new current song — and
            // simply never starts it (MusicPlayback.IsAudible). So a later query reports the track
            // that WOULD be playing, and turning music back on mid-game does not resync it.
            if (int.TryParse(audioResource.Id, out int trackId)) {
                _currentTrack = trackId;
            }
            // Songs (id >= 1001) gate on the game-music flag — audio_PlaySound @ 0x15789 routes songs
            // to audio_song_sub_1505A, which plays only when config.flags & musicOn (0x02) is set.
            if (_preferences != null && !_preferences.Current.GameMusic) {
                _logger.LogInformation("PlaySong suppressed: game music disabled in preferences ({Song}).", audioResource.Name);
                return;
            }
            if (!audioResource.Variants.ContainsKey((byte)soundDriver)) {
                _logger.LogWarning("Audio resource {AudioResourceName} (ID: {AudioId}) does not contain variant for sound driver {SoundDriver}.", audioResource.Name, audioResource.Id, soundDriver);

                return;
            }
            if (audioResource.Variants[(byte)soundDriver].MidiData is not { } midiData) {
                _logger.LogWarning("Audio resource {AudioResourceName} (ID: {AudioId}) does not contain MIDI data for sound driver {SoundDriver}.", audioResource.Name, audioResource.Id, soundDriver);

                return;
            }

            _previewing = false; // a real song takes over from a listening one
            StartSong(audioResource, midiData);
        }

        /// <summary>Loads and starts <paramref name="audioResource"/> on the song player (its MIDI already found).</summary>
        private void StartSong(AudioResource audioResource, byte[] midiData) {
            if (_songPlayer.IsPlaying) {
                _logger.LogInformation("Stopping currently playing song ID {PreviousSongId} (Name: {PreviousSongName}) before playing new song ID {NewSongId} (Name: {NewSongName}).", _currentSongId,
                    _songPlayer.MidiName, audioResource.Id, audioResource.Name);
            }
            _songPlayer.Stop();
            _songPlayer.MidiName = audioResource.Name;
            _songPlayer.Load(midiData);
            // Faithful to the original: a sound flagged looping (field_12_flag bit 0x02) repeats
            // when it reaches the end — e.g. the intro theme keeps playing through the credits.
            _songPlayer.Play(loop: audioResource.IsLooping);
            _currentSongId = audioResource.Id;
            _logger.LogInformation("Playing song: {SongName} (ID: {SongId})", audioResource.Name, _currentSongId);
        }

        private bool _previewing;
        private int _previewAsk; // each start and stop moves it on; a load that finds it moved was cancelled

        /// <summary>
        /// Plays the main menu's song for the settings screen's music slider, so the level can be heard,
        /// when no song is sounding — even with Game Music switched off, as the player is choosing how loud
        /// it should be. It is not the current track: <see cref="StopPreviewSong"/> ends it, and a real
        /// song played meanwhile takes over (TASK-1145).
        /// </summary>
        public async UniTask StartPreviewSongAsync(IResourceProviderService resources) {
            if (_songPlayer == null || _songPlayer.IsPlaying) return;
            int ask = ++_previewAsk;
            AudioResource song = await resources.LoadAssetAsync<AudioResource>(
                MusicSelection.MainMenuTrack.ToString(), this);
            if (ask != _previewAsk || song == null || _songPlayer.IsPlaying
                || !song.Variants.TryGetValue((byte)soundDriver, out AudioDataResource data) || data.MidiData == null) {
                return;
            }
            _songIdBeforePreview = _currentSongId;
            StartSong(song, data.MidiData);
            _previewing = true;
        }

        // StartSong names the listening song as current; the game's own id comes back when it stops.
        private string _songIdBeforePreview;

        /// <summary>Stops the song <see cref="StartPreviewSongAsync"/> started, if it still plays; any other
        /// song is left alone.</summary>
        public void StopPreviewSong() {
            _previewAsk++; // a song still loading for the page must not start after it
            if (!_previewing) return;
            _previewing = false;
            _songPlayer.Stop();
            _currentSongId = _songIdBeforePreview;
        }

        public void PlaySfx(AudioResource audioResource) {
            if (audioResource == null) {
                _logger.LogWarning("PlaySfx: audioResource is null.");

                return;
            }
            // SFX (id < 1001) gate on the sound flag — audio_PlaySound @ 0x15789 plays only when
            // config.flags & soundOn (0x01) is set. Covers UI cues too (MenuSoundService -> PlaySfx).
            if (_preferences != null && !_preferences.Current.Sound) {
                _logger.LogInformation("PlaySfx suppressed: sound disabled in preferences ({Sfx}).", audioResource.Name);
                return;
            }
            (byte[] wavData, byte[] midiData) = SfxPayload(audioResource, (byte)soundDriver);
            // *** A DIGITISED SAMPLE IS PLAYED AS A SAMPLE, AND IT WINS. *** A variant can carry
            // BOTH payloads -- the sentinel channel 0xFE and the real MIDI channels are read in the
            // same loop -- and AudioDataResource's own remark says which one sounds: the WAV. Until
            // this arm existed PlaySfx asked only for MidiData and took the warning return below,
            // so every one of the game's 54 digitised samples was dropped at the last step even
            // though the extractor had already produced it (TASK-601).
            //
            // It belongs HERE and not in PlaySong: audio_PlaySound (@0x15789) splits at 0x3e9, and
            // every sample id is below it. The arm spent one session in PlaySong, where nothing it
            // tests can ever be true -- and the warning below kept firing, which read as "the fix
            // does not work" rather than "the fix is in the other method".
            if (wavData != null) {
                PlaySample(audioResource, wavData);

                return;
            }

            if (midiData == null) {
                _logger.LogWarning("Audio resource {AudioResourceName} (ID: {AudioId}) has no sample and no MIDI data to play.", audioResource.Name, audioResource.Id);

                return;
            }
            // A cue sounded again while it still plays restarts on its own player rather than taking
            // another: the crystal cine sounds the same zap every frame, ten in a row, and used to
            // exhaust the pool of four and log a warning per zap.
            MidiSynthPlayer availablePlayer =
                _activeSfxPlayers.TryGetValue(audioResource.Id, out MidiSynthPlayer same) && same && same.IsPlaying
                    ? same
                    : _sfxPlayers.Find(p => !p.IsPlaying);
            if (availablePlayer == same && same) {
                same.Stop();
            }

            if (availablePlayer) {
                availablePlayer.MidiName = audioResource.Name;
                availablePlayer.Volume = AudioLevels.Sound;
                availablePlayer.Load(midiData);
                // Reset/apply the per-sound loop flag (pool players are reused, so set it every time).
                availablePlayer.Play(loop: audioResource.IsLooping);
                _activeSfxPlayers[audioResource.Id] = availablePlayer;
                if (audioResource.IsLooping) _loopingSfx.Add(audioResource.Id);
                _logger.LogDebug("Playing SFX: {SfxName} (ID: {SfxId}) on {PlayerName}", audioResource.Name, audioResource.Id, availablePlayer.name);
            } else {
                _logger.LogWarning("No available SFX MIDI player for {SfxName} (ID: {SfxId}). Pool size {PoolSize} might be too small.", audioResource.Name, audioResource.Id, _sfxPlayers.Count);
            }
        }

        /// <summary>
        /// What a sound effect plays: the driver variant's digitised sample if it has one (only the
        /// Sound Blaster variant carries samples), else the General MIDI variant's MIDI, else the
        /// driver variant's.
        /// </summary>
        /// <remarks>
        /// <b>General MIDI for effects, whatever the music driver</b> (owner's call, TASK-1089): the game
        /// plays MIDI through a General MIDI soundfont, and 8 of 117 Sound Blaster effects come out of it
        /// near-silent (the Herbal Pack's swoosh renders at 0.007 against 0.383 on the GM variant).
        /// Every effect in the shipped data has a GM variant.
        /// </remarks>
        public static (byte[] Wav, byte[] Midi) SfxPayload(AudioResource audioResource, byte driver) {
            audioResource.Variants.TryGetValue(driver, out AudioDataResource own);
            if (own?.WavData is { } wav) {
                return (wav, null);
            }
            audioResource.Variants.TryGetValue((byte)SoundDriver.GeneralMidi, out AudioDataResource gm);
            return (null, gm?.MidiData ?? own?.MidiData);
        }

        /// <summary>
        /// Play a digitised sample through an ordinary AudioSource.
        /// </summary>
        /// <remarks>
        /// <b>Not through a MidiSynthPlayer</b>, which has nothing to do with a PCM buffer. The
        /// samples come from <see cref="GameData.Resources.Audio.WavePcm"/>, which reads back the
        /// RIFF wrapper the extractor writes -- mono 8-bit unsigned PCM at the resource's own rate.
        ///
        /// <para>One pooled AudioSource, created on demand: these are short one-shots and
        /// PlayOneShot mixes them, so a second sample does not cut the first off.</para>
        /// </remarks>
        private void PlaySample(AudioResource audioResource, byte[] wavData) {
            GameData.Resources.Audio.WavePcm.Pcm? decoded =
                GameData.Resources.Audio.WavePcm.Decode(wavData);
            if (decoded is not { } pcm || pcm.Samples.Length == 0) {
                _logger.LogWarning(
                    "Audio resource {AudioResourceName} (ID: {AudioId}) carries a sample this build cannot decode.",
                    audioResource.Name, audioResource.Id);

                return;
            }

            if (_sampleSource == null) {
                _sampleSource = gameObject.AddComponent<AudioSource>();
                _sampleSource.playOnAwake = false;
            }
            _sampleSource.volume = AudioLevels.Sound;

            // One clip per sample, reused: a clip per play was never destroyed (TASK-1205).
            if (!_sampleClips.TryGetValue(audioResource.Id, out AudioClip clip) || clip == null) {
                clip = AudioClip.Create(audioResource.Name ?? audioResource.Id.ToString(),
                    pcm.Samples.Length / pcm.Channels, pcm.Channels, pcm.SampleRate, stream: false);
                clip.SetData(pcm.Samples, 0);
                _sampleClips[audioResource.Id] = clip;
            }
            _sampleSource.PlayOneShot(clip);
            _sampleEnds[audioResource.Id] = Time.realtimeSinceStartup + clip.length;
            _logger.LogInformation("Playing SAMPLE: {SfxName} (ID: {SfxId}), {Samples} samples at {Rate} Hz",
                audioResource.Name, audioResource.Id, pcm.Samples.Length, pcm.SampleRate);
        }

        /// <summary>Each sample's clip, by sound id, built on its first play.</summary>
        private readonly System.Collections.Generic.Dictionary<string, AudioClip> _sampleClips = new();

        /// <summary>The one AudioSource digitised samples are mixed through.</summary>
        private AudioSource _sampleSource;

        /// <summary>When each sample now sounding ends, for <see cref="IsSfxPlaying"/>.</summary>
        private readonly System.Collections.Generic.Dictionary<string, float> _sampleEnds = new();

        /// <summary>
        /// Whether the SFX with this id is still sounding.
        /// </summary>
        /// <remarks>
        /// <b>Exists so a repeated cue can be SEQUENCED rather than stacked.</b> An item's use sound
        /// carries an extra-repeat count (the Armorer's Hammer strikes three times), and firing
        /// <c>PlaySfx</c> three times in a frame takes three pool players and plays them together —
        /// one louder strike, not three. Asking when the last one finished is what turns that into
        /// a rhythm.
        ///
        /// <para>False for an id that was never played, and for one whose pool player has been
        /// recycled by another sound — both mean "not still going", which is the question.</para>
        /// </remarks>
        public bool IsSfxPlaying(string soundId) =>
            soundId != null
            && ((_activeSfxPlayers.TryGetValue(soundId, out MidiSynthPlayer player)
                    && player != null
                    && player.IsPlaying)
                // A sample has no player to ask; it sounds for its clip's length (forum p=50: the
                // Armorer's Hammer is a sample, and its three strikes fired in one frame).
                || (_sampleEnds.TryGetValue(soundId, out float end) && Time.realtimeSinceStartup < end));

        /// <summary>Stops every looping effect still sounding. A cutscene's end calls it, as the original
        /// unloads the scene's sounds then (<c>soundList_StopAll</c> @0x527dd): a skipped scene never
        /// reaches its own stop command.</summary>
        /// <summary>How many looping effects are still sounding (the build harness reads it).</summary>
        public int SoundingLoops => System.Linq.Enumerable.Count(_loopingSfx, IsSfxPlaying);

        public void StopLoopingSfx() {
            foreach (string id in _loopingSfx) StopSound(id);
            _loopingSfx.Clear();
        }

        public void StopSound(string soundIdToStop) {
            _logger.LogDebug("Attempting to stop sound with ID: {SoundId}", soundIdToStop);

            if (_currentSongId == soundIdToStop) {
                _logger.LogInformation("Stopping song: ID {SongId} (Current MIDI Name: {MidiName})", _currentSongId, _songPlayer.MidiName);
                _songPlayer.Stop();
                _currentSongId = null;
                _currentTrack = MusicPlayback.NoTrack;

                return;
            }

            if (_activeSfxPlayers.TryGetValue(soundIdToStop, out MidiSynthPlayer sfxPlayerToStop)) {
                _logger.LogInformation("Stopping SFX: ID {SfxId} (Player MIDI Name: {MidiName}) on player {PlayerName}", soundIdToStop, sfxPlayerToStop.MidiName, sfxPlayerToStop.name);
                sfxPlayerToStop.Stop();
                _activeSfxPlayers.Remove(soundIdToStop);

                return;
            }

            _logger.LogDebug("Sound ID {SoundId} not found playing as current song or active SFX. No action taken.", soundIdToStop);
        }

        /// <summary>
        /// Change the background music by track id — <c>audio_song_sub_1505A</c>
        ///, the form every context in the original calls.
        /// </summary>
        /// <param name="trackId">
        /// The track wanted, <see cref="MusicPlayback.NoTrack"/> for silence, or
        /// <see cref="MusicPlayback.QueryOnly"/> to read the current track without changing it.
        /// </param>
        /// <returns>
        /// <b>What was playing before</b> — returned in every case, including when nothing changes.
        /// That return value is the whole point: a screen stashes it on entry and passes it back
        /// here on exit to restore the world's music. A version of this that returned void could not
        /// express the idiom.
        /// </returns>
        /// <remarks>
        /// Re-requesting the track already playing is a no-op, not a restart, so re-entering a zone
        /// whose music is already going does not stutter it at the boundary.
        /// </remarks>
        public async UniTask<int> PlayTrackAsync(int trackId, IResourceProviderService resources,
            object owner = null) {
            MusicPlayback.MusicChange change = MusicPlayback.Resolve(trackId, _currentTrack);
            // While a dialog's song lingers, what was "playing before" is the track the linger will
            // hand back to: a fight or screen that takes the music now comes back to that, not to the
            // song (release review 2026-11-28). Taking the music ends the linger.
            int previous = LingerTarget ?? change.PreviousTrack;
            if (trackId != MusicPlayback.QueryOnly) {
                LingerTarget = null;
            }
            if (change.Action == MusicPlayback.MusicAction.None) {
                return previous;
            }

            // *** THE NEW TRACK COUNTS AS CURRENT FROM HERE, BEFORE THE FADE. *** The original's fade
            // blocks the game (audio_song_sub_1505A @0x1505a), so nothing can ask for the track halfway. Ours
            // runs over frames: a dialog opened in it (a fight's outcome line) read the outgoing
            // song as "what was playing" and played it again when it closed (forum p=51).
            int outgoing = _currentTrack;
            _currentTrack = trackId;
            int serial = ++_changeSerial;

            switch (change.Action) {
                case MusicPlayback.MusicAction.Stop:
                    await FadeOutAsync(outgoing, serial);
                    if (serial == _changeSerial) {
                        StopMusic();
                    }

                    break;
                case MusicPlayback.MusicAction.Switch:
                    var song = await resources.LoadAssetAsync<AudioResource>(
                        trackId.ToString(), owner ?? this);

                    if (serial != _changeSerial) {
                        break;   // a newer change took over while this one loaded
                    }
                    if (song == null) {
                        _logger.LogWarning("No audio resource for music track {TrackId}.", trackId);
                    } else {
                        // Fade the outgoing track before the new one starts. The load happens first
                        // so the gap between them is the fade and not the disk.
                        await FadeOutAsync(outgoing, serial);
                        if (serial == _changeSerial) {
                            PlaySong(song);
                        }
                    }

                    break;
            }

            // The newest change is over, however it ended. One that never faded (a song that would not
            // load, a stop with nothing to fade) leaves a cut-short fade's marker behind, and while it
            // is set the music level never reaches the song.
            if (serial == _changeSerial && _fadeFrom != null) {
                _fadeFrom = null;
                ApplyLevels();
            }

            return previous;
        }

        /// <summary>
        /// Enhanced: while a dialog's song plays on after the dialog, the track it will hand back to
        /// (DialogExecutor.RestoreMusic, TASK-1086). Null otherwise.
        /// </summary>
        public int? LingerTarget { get; set; }

        /// <summary>
        /// Ramp the outgoing song to silence over <see cref="MusicPlayback.FadeSeconds"/>, then
        /// restore the player's volume so the next song starts at full.
        /// </summary>
        /// <remarks>
        /// The original hands a rate to the sound driver and waits a fixed number of ticks for it;
        /// <see cref="MusicPlayback.FadeRate"/> is a DOS driver value with no meaning here, so what
        /// is reproduced is the observable part — the outgoing track takes about that long to reach
        /// silence instead of being cut off.
        ///
        /// <para>Returns immediately when nothing is playing, which is what keeps the first track of
        /// a session from waiting through a fade of silence.</para>
        /// </remarks>
        private async UniTask FadeOutAsync(int outgoing, int serial) {
            if (_songPlayer == null || !MusicPlayback.NeedsFadeOut(outgoing)) {
                return;
            }

            float startVolume = _fadeFrom ??= AudioLevels.Music;
            double elapsed = 0;
            double total = MusicPlayback.FadeSeconds;

            while (elapsed < total) {
                if (serial != _changeSerial) {
                    return;   // a newer change fades from here, from the same starting level
                }
                elapsed += Time.unscaledDeltaTime;
                _songPlayer.Volume =
                    startVolume * (float)MusicPlayback.FadeVolumeFractionAt(elapsed);
                await UniTask.Yield();
            }

            _fadeFrom = null;
            _songPlayer.Volume = AudioLevels.Music;   // the next song starts at the player's level, which may have moved meanwhile
        }

        /// <summary>Stop the currently-playing background song (SFX are left alone). Mirrors the
        /// original's <c>audio_song_sub_1505A(-1)</c>, which the zone load issues for every zone that
        /// has no music of its own — which is most of them; see
        /// <see cref="MusicSelection.ForZone"/>.</summary>
        public void StopMusic() {
            if (_songPlayer == null) {
                return;
            }
            _logger.LogInformation("Stopping background music (song ID {SongId}).", _currentSongId);
            _songPlayer.Stop();
            _currentSongId = null;
            _currentTrack = MusicPlayback.NoTrack;
        }
    }

    internal enum SoundDriver : byte {
        SoundBlaster = 0x00,
        GeneralMidi = 0x07,
        MT32 = 0x0C,
        PcSpeaker = 0x12,
        Tandy = 0x13
    }
}