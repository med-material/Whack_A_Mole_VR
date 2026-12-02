using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

[System.Serializable]
public class CountDownEvent : UnityEvent<int> { }

[System.Serializable]
public class TimeUpdateEvent : UnityEvent<float> { }

[System.Serializable]
public class StateUpdateEvent : UnityEvent<GameDirector.GameState> { }

[System.Serializable]
public class SpeedUpdateEvent : UnityEvent<string, string> { }

[System.Serializable]
public class ParticipantChangeEvent : UnityEvent<int> { }

[System.Serializable]
public class TestChangeEvent : UnityEvent<int> { }

[System.Serializable]
public class CalibrationEvent : UnityEvent { }

[System.Serializable]
public class CalibrationEventTuple
{
    [SerializeField] public string type;
    [SerializeField] public CalibrationEvent calibrationEvent;
}


/*
Base class of the game. Launches and stops the game. Contains the different game's parameters.
*/

public class GameDirector : MonoBehaviour
{
    public enum GameState { CountDown, Paused, Playing, Stopped }

    [SerializeField]
    public SoundManager soundManager;

    [SerializeField]
    private WallManager wallManager;

    [SerializeField]
    private LoggingManager loggingManager;

    [SerializeField]
    private ProfileManager profileManager;

    //temporarily serialized field for game test
    [SerializeField]
    private float gameDuration;

    private float gameDefaultDuration;
    //temporarily serialized field for game test
    [SerializeField]
    private string gameDifficulty;

    [SerializeField]
    private float gameWarmUpTime = 3f;

    [SerializeField]
    private float moleExpiringDuration = .2f;

    [SerializeField]
    public TimeUpdateEvent timeUpdate;

    [SerializeField]
    public StateUpdateEvent stateUpdate;

    [SerializeField]
    public CountDownEvent countUpdate;

    [SerializeField]
    public CalibrationEventTuple[] calibrationEvent;

    [SerializeField]
    public ParticipantChangeEvent participantChanged = new ParticipantChangeEvent();

    [SerializeField]
    public TestChangeEvent testChanged = new TestChangeEvent();

    public static string currentPlayPeriod = null;

    private Dictionary<string, float> difficultySettings;
    private Coroutine spawnTimer;
    private float currentGameTimeLeft;
    private float currentMoleTimeLeft;
    private GameState gameState = GameState.Stopped;
    private LoggerNotifier loggerNotifier;
    private PatternManager patternManager;
    private ModifiersManager modifiersManager;
    private SpeedUpdateEvent speedUpdateEvent = new SpeedUpdateEvent();
    private int participantId = 0;
    private int testId = 0;
    private Pointer[] allPointers;

    private Dictionary<string, Dictionary<string, float>> difficulties = new Dictionary<string, Dictionary<string, float>>(){
        {"Slow", new Dictionary<string, float>(){
            {"spawnRate", 3.5f},
            {"spawnVariance", .1f},
            {"lifeTime", 5f},
            {"fakeCoeff", .1f},
        }},
        {"Normal", new Dictionary<string, float>(){
            {"spawnRate", 2.25f},
            {"spawnVariance", .3f},
            {"lifeTime", 4f},
            {"fakeCoeff", .2f},
        }},
        {"Fast", new Dictionary<string, float>(){
            {"spawnRate", 1f},
            {"spawnVariance", .5f},
            {"lifeTime", 3f},
            {"fakeCoeff", .3f},
        }}
    };

    private void Awake()
    {
        patternManager = FindObjectOfType<PatternManager>();
        modifiersManager = FindObjectOfType<ModifiersManager>();
        gameDefaultDuration = gameDuration;
        initGamePeriod();

#if UNITY_ANDROID && !UNITY_EDITOR
Invoke(nameof(StartGame), 2f);
#endif

    }

    public static void initGamePeriod()
    {
        currentPlayPeriod = "PreGame";
    }

    private void Update()
    {
        if (!wallManager) wallManager = FindObjectOfType<WallManager>();
    }
    private void ResetPointerShootOrder()
    {
        allPointers = FindObjectsOfType<Pointer>();

        foreach (Pointer pointer in allPointers)
        {
            pointer.ResetShootOrder();
        }

    }

    private void ResetMoleSpawnOrder()
    {
        wallManager.ResetMoleSpawnOrder();
    }

    void Start()
    {

        // Initialization of the LoggerNotifier. Here we will only pass parameters to PersistentEvent, even if we will also raise Events.
        loggerNotifier = new LoggerNotifier(persistentEventsHeadersDefaults: new Dictionary<string, string>(){
            {"GameState", "NULL"},
            {"GameDuration", "NULL"},
            {"GameSpeed", "NULL"},
            {"GameTimeSpent", "NULL"},
            {"GameTimeLeft", "NULL"},
            {"ParticipantId", "NULL"},
            {"TestId", "NULL"}
        });
        // Initialization of the starting values of the parameters.
        loggerNotifier.InitPersistentEventParameters(new Dictionary<string, object>(){
            {"GameState", System.Enum.GetName(typeof(GameDirector.GameState), gameState)},
            {"GameDuration", gameDuration.ToString()},
            {"GameSpeed", gameDifficulty},
            {"GameTimeSpent", 0},
            {"GameTimeLeft",gameDuration},
            {"ParticipantId", 0},
            {"TestId", 0}
        });
    }

    public void CountDownGame()
    {
        if (gameState == GameState.Playing) return;
        UpdateState(GameState.CountDown);

        if (patternManager.PatternLoaded())
        {
            // Treatment Programs build their own countdowns.
            StartGame();
        }
        else
        {
            StartCoroutine(WaitStartGame(gameWarmUpTime));
        }
    }

    // Starts the game.
    public void StartGame()
    {
        if (gameState == GameState.Playing) return;
        LoadDifficulty();
        modifiersManager.LogState();

        if (patternManager.PlayPattern())
        {
            gameDuration = patternManager.GetPatternDuration();
            loggerNotifier.NotifyLogger(overrideEventParameters: new Dictionary<string, object>()
            {
                {"GameDuration", patternManager.GetPatternDuration()}
            });
            StartCoroutine(WaitEndGame(patternManager.GetPatternDuration()));
        }
        else
        {
            gameDuration = gameDefaultDuration;
            loggerNotifier.NotifyLogger(overrideEventParameters: new Dictionary<string, object>()
            {
                {"GameDuration", gameDuration}
            });
            wallManager.Enable();
            StartMoleTimer(gameWarmUpTime);
            StartCoroutine(WaitEndGame(gameDuration));
        }

        UpdateState(GameState.Playing);
        Mole.ResetMoleOccurrenceIDCounter();
        currentPlayPeriod = "Game";
        loggerNotifier.NotifyLogger("Game Started", EventLogger.EventType.GameEvent, new Dictionary<string, object>()
        {
            {"GameState", System.Enum.GetName(typeof(GameDirector.GameState), gameState)}
        });
    }

    // Stops the game.
    public void StopGame()
    {
        if (gameState == GameState.Stopped) return;

        Dictionary<string, string> props = profileManager.GetSelectedProfileProperties();
        Dictionary<string, object> metaLog = new Dictionary<string, object>()
        {
            {"SessionDuration", gameDuration - currentGameTimeLeft},
            {"SessionState", "Interrupted"},
            {"ProfileName", ProfileValue(props, "Name")},
            {"Age", ProfileValue(props, "Age")},
            {"Gender", ProfileValue(props, "Gender")},
            {"Handedness", ProfileValue(props, "Handedness")},
            {"InjuryDate", ProfileValue(props, "InjuryDate")},
            {"ProfileGroup", ProfileValue(props, "Group")},
            {"ProfileID", profileManager.GetSelectedProfileId() ?? "NULL"},
            {"ParticipantID", participantId},
            {"testID", testId}
        };
        loggingManager.Log("Meta", metaLog);
        currentPlayPeriod = "PostGame";
        loggerNotifier.NotifyLogger("Game Stopped", EventLogger.EventType.GameEvent, new Dictionary<string, object>()
        {
            {"GameState", System.Enum.GetName(typeof(GameDirector.GameState), gameState)}
        });
        ResetPointerShootOrder();
        ResetMoleSpawnOrder();
        FinishGame();
    }

    // Pauses/unpauses the game.
    public void PauseUnpauseGame()
    {
        if (gameState == GameState.Stopped) return;

        if (gameState == GameState.Playing)
        {
            patternManager.PauseUnpausePattern(true);
            UpdateState(GameState.Paused);
            wallManager.SetPauseMole(true);
            loggerNotifier.NotifyLogger("Game Paused", EventLogger.EventType.GameEvent, new Dictionary<string, object>()
            {
                {"GameState", System.Enum.GetName(typeof(GameDirector.GameState), gameState)}
            });
        }
        else if (gameState == GameState.Paused)
        {
            patternManager.PauseUnpausePattern(false);
            UpdateState(GameState.Playing);
            wallManager.SetPauseMole(false);
            loggerNotifier.NotifyLogger("Game Unpaused", EventLogger.EventType.GameEvent, new Dictionary<string, object>()
            {
                {"GameState", System.Enum.GetName(typeof(GameDirector.GameState), gameState)}
            });
        }
    }

    // Sets the game duration.
    public void SetGameDuration(float duration)
    {
        if (gameState == GameState.Playing) return;
        gameDefaultDuration = duration;
    }

    public void SetParticipant(int participant)
    {
        participantId = participant;
        loggerNotifier.NotifyLogger("Participant ID Updated", EventLogger.EventType.DefaultEvent, new Dictionary<string, object>()
        {
            {"ParticipantId", 0},
        });
        participantChanged.Invoke(participantId);
    }

    public int GetParticipant()
    {
        return participantId;
    }

    public void SetTest(int test)
    {
        testId = test;
        loggerNotifier.NotifyLogger("Test ID Updated", EventLogger.EventType.DefaultEvent, new Dictionary<string, object>()
        {
            {"TestId", 0},
        });
        testChanged.Invoke(testId);
    }

    public int GetTest()
    {
        return testId;
    }

    public void InvokeCalibrationEvent(string type)
    {
        foreach (CalibrationEventTuple cet in calibrationEvent)
        {
            if (cet.type == type)
            {
                cet.calibrationEvent.Invoke();
                loggerNotifier.NotifyLogger("Calibration Event Invoked", EventLogger.EventType.DefaultEvent, new Dictionary<string, object>()
                {
                    {"GameMessage", type},
                });
                return;
            }
        }

        Debug.LogError("Calibration Event of type " + type + " not found.");
    }

    // Sets the game difficulty.
    public void SetDifficulty(string difficulty)
    {
        if (difficulty == gameDifficulty) return;
        if (!difficulties.ContainsKey(difficulty)) return;
        gameDifficulty = difficulty;
        LoadDifficulty();

        loggerNotifier.NotifyLogger("Game Speed Changed To " + gameDifficulty, EventLogger.EventType.ModifierEvent, new Dictionary<string, object>()
            {
                {"GameSpeed", gameDifficulty}
            });

        speedUpdateEvent.Invoke("GameSpeed", gameDifficulty);
    }

    // Returns the Mole expiring duration
    public float GetMoleExpiringDuration()
    {
        return moleExpiringDuration;
    }

    // Returns the difficulty update event
    public UnityEvent<string, string> GetDifficultyUpdateEvent()
    {
        return speedUpdateEvent;
    }

    // Loads the difficulty.
    private void LoadDifficulty()
    {
        difficulties.TryGetValue(gameDifficulty, out difficultySettings);
    }

    // Updates the state of the game (playing, stopped, paused) and raises an event to notify any listener (UI, logger...).
    private void UpdateState(GameState newState)
    {
        gameState = newState;
        stateUpdate.Invoke(gameState);
    }

    private void FinishGame()
    {
        if (gameState == GameState.Stopped) return;
        UpdateState(GameState.Stopped);
        patternManager.StopPattern();
        StopAllCoroutines();
        wallManager.Disable();
        modifiersManager.SetDefaultModifiers();
    }

    private void SpawnMole(float lifeTime, bool fakeCoeff)
    {
        Mole.MoleType type = Mole.MoleType.SimpleTarget;
        Mole.MoleOutcome outcome = Mole.MoleOutcome.Valid;

        if (fakeCoeff)
        {
            if (((int)currentGameTimeLeft) % 2 == 0)
            {
                type = Mole.MoleType.DistractorLeft;
            }
            else
            {
                type = Mole.MoleType.DistractorRight;
            }
        }

        wallManager.ActivateRandomMole(lifeTime, moleExpiringDuration, type, outcome);
    }

    private void StartMoleTimer(float setTime = -1)
    {
        if (setTime == -1)
        {
            float variance = Random.Range(-difficultySettings["spawnVariance"], difficultySettings["spawnVariance"]);
            spawnTimer = StartCoroutine(WaitSpawnMole(difficultySettings["spawnRate"] + variance));
        }
        else
        {
            spawnTimer = StartCoroutine(WaitSpawnMole(setTime));
        }
    }

    // Waits a given time before starting the game
    private IEnumerator WaitStartGame(float duration)
    {
        float currentCountDownLeft = duration;
        int currentCountDownLeftRounded = -1;
        int prevCount = -1;

        while (currentCountDownLeft > -0.9)
        {
            prevCount = currentCountDownLeftRounded;

            if (gameState == GameState.CountDown)
            {
                currentCountDownLeft -= Time.deltaTime;
            }
            currentCountDownLeftRounded = (int)Mathf.Ceil(currentCountDownLeft);

            if (currentCountDownLeftRounded != prevCount)
            {
                Dictionary<string, object> data = new Dictionary<string, object>()
                {
                    {"CountDown", currentCountDownLeftRounded}
                };
                countUpdate.Invoke(currentCountDownLeftRounded);
                soundManager.PlaySound(gameObject, SoundManager.Sound.countdown);
                loggerNotifier.NotifyLogger("CountDown " + currentCountDownLeftRounded.ToString(), EventLogger.EventType.GameEvent);
            }
            yield return null;
        }

        StartGame();
    }

    // Waits a given time before activating a new Mole
    private IEnumerator WaitSpawnMole(float duration)
    {
        currentMoleTimeLeft = duration;
        while (currentMoleTimeLeft > 0)
        {
            if (gameState == GameState.Playing)
            {
                currentMoleTimeLeft -= Time.deltaTime;
            }
            yield return null;
        }
        OnSpawnMoleTimeout();
    }

    private void OnSpawnMoleTimeout()
    {
        SpawnMole(difficultySettings["lifeTime"], Random.Range(0f, 1f) <= difficultySettings["fakeCoeff"]);
        StartMoleTimer();
    }

    // Waits a given time before stopping the game
    private IEnumerator WaitEndGame(float duration)
    {
        currentGameTimeLeft = duration;
        float currentGameDuration = duration;

        while (currentGameTimeLeft > 0)
        {
            if (gameState == GameState.Playing)
            {
                currentGameTimeLeft -= Time.deltaTime;
                timeUpdate.Invoke(currentGameTimeLeft);
                loggerNotifier.NotifyLogger(overrideEventParameters: new Dictionary<string, object>()
                {
                    {"GameTimeSpent", currentGameDuration - currentGameTimeLeft},
                    {"GameTimeLeft", currentGameTimeLeft}
                });
            }
            yield return null;
        }
        timeUpdate.Invoke(0f);

        loggerNotifier.NotifyLogger(overrideEventParameters: new Dictionary<string, object>()
        {
            {"GameTimeSpent", gameDuration},
            {"GameTimeLeft", 0f}
        });

        OnGameEndTimeout();
    }

    private void OnGameEndTimeout()
    {
        Dictionary<string, string> props = profileManager.GetSelectedProfileProperties();

        Dictionary<string, object> metaLog = new Dictionary<string, object>()
        {
            {"SessionDuration", gameDuration - currentGameTimeLeft},
            {"ProfileName", ProfileValue(props, "Name")},
            {"Age", ProfileValue(props, "Age")},
            {"Gender", ProfileValue(props, "Gender")},
            {"Handedness", ProfileValue(props, "Handedness")},
            {"InjuryDate", ProfileValue(props, "InjuryDate")},
            {"ProfileGroup", ProfileValue(props, "Group")},
            {"ProfileID", profileManager.GetSelectedProfileId() ?? "NULL"},
            {"SessionState", "Finished"},
            {"ParticipantID", participantId},
            {"TestID", testId}
        };
        loggingManager.Log("Meta", metaLog);
        currentPlayPeriod = "PostGame";
        loggerNotifier.NotifyLogger("Game Finished", EventLogger.EventType.GameEvent, new Dictionary<string, object>()
        {
            {"GameState", System.Enum.GetName(typeof(GameDirector.GameState), gameState)}
        });
        FinishGame();
    }

    // No profile is selected when the game runs without a therapist (standalone Android),
    // so GetSelectedProfileProperties() returns null. Log "NULL" instead of throwing,
    // which would abort the end-of-game routine and leave the game running forever.
    private static string ProfileValue(Dictionary<string, string> props, string key)
    {
        string value;
        return props != null && props.TryGetValue(key, out value) ? value : "NULL";
    }

    void OnApplicationQuit()
    {
    }

}