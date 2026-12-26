namespace PcsxTizenTv;

/// <summary>Navegação de abas da biblioteca da edição unificada.</summary>
internal static class LibraryEditionPages
{
    private const int PageGames = 0;
    private const int PageCount = 6;

    internal static bool IsPageAvailable(int page) => page >= 0 && page < PageCount;

    internal static int Normalize(int page) =>
        IsPageAvailable(page) ? page : PageGames;

    internal static int Step(int page, int delta)
    {
        var p = page;
        for (var i = 0; i < PageCount; i++)
        {
            p = (p + delta + PageCount) % PageCount;
            if (IsPageAvailable(p))
                return p;
        }

        return PageGames;
    }

    internal static string FooterTabs => "△▽ lista    ◁▷ JOGOS | REDE | VIDEO | CAPAS | ARMAZ | MENU    OK    Voltar";
}
