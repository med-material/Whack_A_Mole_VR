using System.IO;
using UnityEngine;

/*
AndroidAutoExport
- Standalone Android builds (Focus Vision / Quest) have no therapist screen, so nobody can press
  "Keep this session?" in the Therapist UI after a game, and the logs are never written.
- This saves all logs as CSV automatically every time a game ends (Playing/Paused -> Stopped),
  the same way the Therapist UI does on PC, then starts a new session for the next game.
- Logs go to <persistentDataPath>/WAM_Logs, i.e. /sdcard/Android/data/<bundle id>/files/WAM_Logs,
  which can be copied off the headset over USB or with `adb pull`.
- No scene setup needed: it hooks itself up after the first scene loads. GameDirector and
  LoggingManager are kept between scenes, so the hook stays valid.
- Compiled only into Android players; PC builds and the editor are unchanged.
*/
public static class AndroidAutoExport
{
#if UNITY_ANDROID && !UNITY_EDITOR
    private const string LogFolderName = "WAM_Logs";

    private static LoggingManager loggingManager;
    private static GameDirector.GameState lastState = GameDirector.GameState.Stopped;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Init()
    {
        loggingManager = Object.FindObjectOfType<LoggingManager>();
        GameDirector gameDirector = Object.FindObjectOfType<GameDirector>();
        if (loggingManager == null || gameDirector == null)
        {
            Debug.LogWarning("[AndroidAutoExport] LoggingManager or GameDirector not found; logs will not be saved automatically.");
            return;
        }

        string logPath = Path.Combine(Application.persistentDataPath, LogFolderName);
        Directory.CreateDirectory(logPath);
        loggingManager.SetSavePath(logPath);

        // Runtime listeners run after the scene-wired ones, so the loggers have finished their rows by then.
        gameDirector.stateUpdate.AddListener(OnGameStateUpdate);
        Debug.Log("[AndroidAutoExport] Logs will be saved to " + logPath);
    }

    private static void OnGameStateUpdate(GameDirector.GameState newState)
    {
        bool gameEnded = newState == GameDirector.GameState.Stopped
            && (lastState == GameDirector.GameState.Playing || lastState == GameDirector.GameState.Paused);
        lastState = newState;
        if (!gameEnded) return;

        // CSV only: there are no MySQL credentials on the headset.
        loggingManager.SaveAllLogs(clear: true, targetType: TargetType.CSV);
        loggingManager.NewFilestamp();
        GameDirector.initGamePeriod();

        // Keep the (hidden) Therapist UI in step, as if "Keep this session?" had been answered.
        GameStateContainer gameStateContainer = Object.FindObjectOfType<GameStateContainer>(true);
        if (gameStateContainer != null) gameStateContainer.Reset();

        Debug.Log("[AndroidAutoExport] Game ended; logs saved.");
    }
#endif
}
