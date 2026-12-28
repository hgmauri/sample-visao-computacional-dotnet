namespace InspecaoEpi;

public sealed class OpcoesDeVisao
{
    /// <summary>Acima disso a câmera está mandando resolução demais: custa tokens e não melhora a inspeção.</summary>
    public long TamanhoMaximoEmBytes { get; set; } = 8 * 1024 * 1024;

    /// <summary>Abaixo disso não dá para ver capacete nem óculos.</summary>
    public int LadoMinimoEmPixels { get; set; } = 320;

    /// <summary>Nível de detalhe da imagem para o modelo: low, high ou auto.</summary>
    public string Detalhe { get; set; } = "high";

    /// <summary>Abaixo dessa confiança o resultado vai para revisão humana.</summary>
    public double LimiarDeConfianca { get; set; } = 0.75;

    /// <summary>A mesma foto na mesma área não é analisada de novo dentro dessa janela.</summary>
    public int CacheEmMinutos { get; set; } = 10;

    /// <summary>Depois disso a imagem é apagada e só o resultado fica (LGPD: guarde o mínimo).</summary>
    public int RetencaoDaImagemEmHoras { get; set; } = 24;

    public int InspecoesPorMinuto { get; set; } = 60;

    public int TimeoutDoModeloEmSegundos { get; set; } = 60;
}

public sealed class OpcoesDeRegras
{
    /// <summary>EPI obrigatório por área da obra.</summary>
    public Dictionary<string, string[]> Areas { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
