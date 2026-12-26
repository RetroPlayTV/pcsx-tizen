using System;
using ElmSharp;

namespace PcsxTizenTv;

/// <summary>Comando IR via Ecore (recomendado Samsung TV .NET). NUI KeyEvent so falha nas setas em muitos modelos.</summary>
internal sealed class TvEcoreRemote : IDisposable
{
    private EcoreEvent<EcoreKeyEventArgs>? _down;
    private EcoreEvent<EcoreKeyEventArgs>? _up;

    internal event Action<string?, int, bool>? Key;

    internal void Start()
    {
        if (_down != null)
            return;
        _down = new EcoreEvent<EcoreKeyEventArgs>(EcoreEventType.KeyDown, EcoreKeyEventArgs.Create);
        _up = new EcoreEvent<EcoreKeyEventArgs>(EcoreEventType.KeyUp, EcoreKeyEventArgs.Create);
        _down.On += OnDown;
        _up.On += OnUp;
        HostDiag.Note("ecore remote ativo");
    }

    private void OnDown(object? sender, EcoreKeyEventArgs e) => Deliver(e, true);

    private void OnUp(object? sender, EcoreKeyEventArgs e) => Deliver(e, false);

    private void Deliver(EcoreKeyEventArgs e, bool down)
    {
        var name = e.KeyName;
        var code = e.KeyCode;
        if (EcoreMainloop.IsMainThread)
        {
            Key?.Invoke(name, code, down);
            return;
        }

        EcoreMainloop.PostAndWakeUp(() => Key?.Invoke(name, code, down));
    }

    public void Dispose()
    {
        if (_down != null)
        {
            _down.On -= OnDown;
            _down.Dispose();
            _down = null;
        }

        if (_up != null)
        {
            _up.On -= OnUp;
            _up.Dispose();
            _up = null;
        }
    }
}