using DeckPanel.Core.Audio;

namespace DeckPanel.Core.Mic;

/// <summary>
/// Ответвление обработанного микрофона в микс Audience. Движок микрофона пишет сюда готовый звук, а выход Audience
/// подключает свой буфер, когда голос нужен зрителям. Без подключённого буфера запись ничего не делает.
/// </summary>
public sealed class MicTap
{
    private volatile FloatRing? _ring;
    private volatile float _level;

    /// <summary>Громкость голоса в эфире: 0 значит, что голос зрителям не идёт.</summary>
    public float Level { get => _level; set => _level = Math.Clamp(value, 0f, 1.5f); }

    /// <summary>Буфер источника «микрофон» в смесителе Audience; null, пока Audience не работает.</summary>
    public FloatRing? Ring { get => _ring; set => _ring = value; }

    /// <summary>Пишет моно-блок в буфер как стерео с учётом громкости. Вызывается потоком захвата микрофона.</summary>
    public void Write(float[] mono, int count)
    {
        var ring = _ring;
        var level = _level;
        if (ring is null || level <= 0f || count <= 0) return;
        var stereo = new float[count * 2];
        for (var i = 0; i < count; i++)
        {
            var v = mono[i] * level;
            stereo[i * 2] = v;
            stereo[i * 2 + 1] = v;
        }
        ring.Write(stereo, 0, stereo.Length);
    }
}
