using InspecaoEpi.Regras;

namespace InspecaoEpi.Inspecoes;

public sealed record Indicadores(
    int Inspecoes,
    int Conformes,
    int NaoConformes,
    int EmRevisaoHumana,
    double PercentualParaRevisao,
    int Revisadas,
    int ConcordanciasComORevisor,
    int NaoConformidadesPerdidas,
    int FalsosAlarmes,
    double? Concordancia,
    long TokensDeEntrada,
    long TokensDeSaida);

/// <summary>
/// A revisão humana vira gabarito: compara o que o modelo decidiu com o que o revisor decidiu.
/// "Não conformidade perdida" (modelo disse conforme, revisor disse que não) é o erro mais caro.
/// </summary>
public static class Metricas
{
    public static Indicadores Calcular(IReadOnlyList<Inspecao> inspecoes)
    {
        var total = inspecoes.Count;
        var revisao = inspecoes.Count(i => i.Decisao == Decisao.RevisaoHumana);

        // Só entram na concordância as que o modelo decidiu sozinho e um humano auditou
        var auditadas = inspecoes.Where(i => i.Revisao is not null && i.Decisao != Decisao.RevisaoHumana).ToList();
        var concordancias = auditadas.Count(i => i.Revisao!.Decisao == i.Decisao);
        var perdidas = auditadas.Count(i => i.Decisao == Decisao.Conforme && i.Revisao!.Decisao == Decisao.NaoConforme);
        var falsosAlarmes = auditadas.Count(i => i.Decisao == Decisao.NaoConforme && i.Revisao!.Decisao == Decisao.Conforme);

        return new Indicadores(
            total,
            inspecoes.Count(i => i.Decisao == Decisao.Conforme),
            inspecoes.Count(i => i.Decisao == Decisao.NaoConforme),
            revisao,
            total == 0 ? 0 : Math.Round(100.0 * revisao / total, 1),
            inspecoes.Count(i => i.Revisao is not null),
            concordancias,
            perdidas,
            falsosAlarmes,
            auditadas.Count == 0 ? null : Math.Round(100.0 * concordancias / auditadas.Count, 1),
            inspecoes.Sum(i => i.TokensDeEntrada ?? 0),
            inspecoes.Sum(i => i.TokensDeSaida ?? 0));
    }
}
