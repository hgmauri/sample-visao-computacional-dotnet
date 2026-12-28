using System.Globalization;
using Microsoft.Extensions.Options;
using InspecaoEpi.Imagens;
using InspecaoEpi.Visao;

namespace InspecaoEpi.Regras;

public enum Decisao
{
    Conforme,
    NaoConforme,
    RevisaoHumana,
}

public sealed record Parecer(Decisao Decisao, IReadOnlyList<string> Motivos, ResultadoDoModelo? ResultadoValidado);

/// <summary>
/// O modelo descreve o que vê; a regra de negócio decide. Assim dá para mudar o EPI exigido
/// por área, ou o limiar de confiança, sem mexer em prompt nem reprocessar imagem.
/// </summary>
public sealed class RegrasDeEpi(IOptions<OpcoesDeRegras> regras, IOptions<OpcoesDeVisao> visao)
{
    public bool AreaExiste(string area) => regras.Value.Areas.ContainsKey(area);

    public IReadOnlyList<string> Areas => [.. regras.Value.Areas.Keys];

    public Parecer Decidir(string area, ImagemRecebida imagem, AnaliseVisual analise)
    {
        if (analise.Resultado is null)
            return new(Decisao.RevisaoHumana, [analise.Falha ?? "Sem resposta do modelo."], null);

        var (resultado, avisos) = Validar(analise.Resultado, imagem);
        var motivos = new List<string>(avisos);

        if (resultado.Qualidade != QualidadeDaImagem.Boa)
        {
            motivos.Insert(0, $"Imagem {resultado.Qualidade.ToString().ToLowerInvariant()}: {resultado.MotivoDaQualidade ?? "sem detalhe"}. Peça uma nova captura.");
            return new(Decisao.RevisaoHumana, motivos, resultado);
        }

        if (resultado.Confianca < visao.Value.LimiarDeConfianca)
        {
            motivos.Insert(0, string.Create(CultureInfo.InvariantCulture,
                $"Confiança {resultado.Confianca:0.00} abaixo do limiar {visao.Value.LimiarDeConfianca:0.00}."));
            return new(Decisao.RevisaoHumana, motivos, resultado);
        }

        if (resultado.Pessoas.Count == 0)
        {
            motivos.Insert(0, "Nenhuma pessoa na imagem.");
            return new(Decisao.Conforme, motivos, resultado);
        }

        var exigidos = regras.Value.Areas[area];
        var faltas = new List<string>();
        var naoVisiveis = new List<string>();

        foreach (var pessoa in resultado.Pessoas)
        {
            foreach (var epi in exigidos)
            {
                var status = StatusDe(pessoa, epi);
                if (status == StatusDoEpi.Ausente) faltas.Add($"Pessoa {pessoa.Numero} sem {Nome(epi)}.");
                else if (status == StatusDoEpi.NaoVisivel) naoVisiveis.Add($"Pessoa {pessoa.Numero}: {Nome(epi)} não visível.");
            }
        }

        // Falta confirmada pesa mais do que dúvida: um alerta não espera a revisão das outras pessoas.
        if (faltas.Count > 0)
            return new(Decisao.NaoConforme, [.. faltas, .. naoVisiveis, .. motivos], resultado);

        if (naoVisiveis.Count > 0)
            return new(Decisao.RevisaoHumana, [.. naoVisiveis, .. motivos], resultado);

        return new(Decisao.Conforme, [$"Todos usam o EPI exigido na área {area}.", .. motivos], resultado);
    }

    /// <summary>
    /// Nunca confie cegamente no que o modelo devolveu: confiança fora de 0..1, caixa fora da
    /// imagem e numeração repetida acontecem. Corrige o que dá e registra o aviso.
    /// </summary>
    public static (ResultadoDoModelo Resultado, List<string> Avisos) Validar(ResultadoDoModelo bruto, ImagemRecebida imagem)
    {
        var avisos = new List<string>();
        var confianca = Math.Clamp(bruto.Confianca, 0, 1);
        if (Math.Abs(confianca - bruto.Confianca) > double.Epsilon)
            avisos.Add("Confiança fora de 0..1 ajustada.");

        var pessoas = new List<PessoaDetectada>();
        foreach (var p in bruto.Pessoas ?? [])
        {
            var x = Math.Clamp(p.Caixa.X, 0, imagem.Largura - 1);
            var y = Math.Clamp(p.Caixa.Y, 0, imagem.Altura - 1);
            var largura = Math.Clamp(p.Caixa.Largura, 0, imagem.Largura - x);
            var altura = Math.Clamp(p.Caixa.Altura, 0, imagem.Altura - y);

            if (largura < 4 || altura < 4)
            {
                avisos.Add($"Pessoa {p.Numero} descartada: caixa fora da imagem.");
                continue;
            }

            if (x != p.Caixa.X || y != p.Caixa.Y || largura != p.Caixa.Largura || altura != p.Caixa.Altura)
                avisos.Add($"Caixa da pessoa {p.Numero} ajustada aos limites da imagem.");

            pessoas.Add(p with { Numero = pessoas.Count + 1, Caixa = new Caixa(x, y, largura, altura) });
        }

        return (bruto with { Confianca = confianca, Pessoas = pessoas }, avisos);
    }

    public static StatusDoEpi StatusDe(PessoaDetectada pessoa, string epi) => epi.ToLowerInvariant() switch
    {
        "capacete" => pessoa.Capacete,
        "colete" => pessoa.Colete,
        "oculos" => pessoa.Oculos,
        "luvas" => pessoa.Luvas,
        _ => throw new InvalidOperationException($"EPI desconhecido na configuração: {epi}"),
    };

    public static string Nome(string epi) => epi.ToLowerInvariant() switch
    {
        "oculos" => "óculos de proteção",
        "colete" => "colete de alta visibilidade",
        _ => epi.ToLowerInvariant(),
    };
}
