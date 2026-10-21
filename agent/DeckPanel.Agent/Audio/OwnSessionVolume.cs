using NAudio.CoreAudioApi;

namespace DeckPanel.Agent.Audio;

/// <summary>
/// Windows помнит громкость сессии приложения на каждом устройстве. Если когда-то она была занижена (или её занизил микшер),
/// собственный вывод агента на виртуальный кабель играет тихо или беззвучно. После запуска вывода выставляем собственной сессии
/// полную громкость без mute.
/// </summary>
internal static class OwnSessionVolume
{
    public static void Reset(MMDevice device)
    {
        var pid = (uint)Environment.ProcessId;
        _ = Task.Run(async () =>
        {
            // сессия появляется не сразу после Play, поэтому пробуем несколько раз
            for (var attempt = 0; attempt < 6; attempt++)
            {
                await Task.Delay(250);
                try
                {
                    var sessions = device.AudioSessionManager.Sessions;
                    var done = false;
                    for (var i = 0; i < sessions.Count; i++)
                    {
                        var s = sessions[i];
                        if (s.GetProcessID != pid) continue;
                        s.SimpleAudioVolume.Volume = 1f;
                        s.SimpleAudioVolume.Mute = false;
                        done = true;
                    }
                    if (done) return;
                }
                catch (Exception) { /* устройство занято или исчезло: попробуем ещё раз */ }
            }
        });
    }
}
