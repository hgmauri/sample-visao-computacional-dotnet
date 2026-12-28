using Microsoft.Extensions.Options;
using InspecaoEpi.Imagens;
using InspecaoEpi.Regras;
using InspecaoEpi.Visao;

namespace InspecaoEpi.Inspecoes;

public sealed record ResultadoDaInspecao(Inspecao? Inspecao, bool DeCache, ErroDeImagem? Erro);

/// <summary>Validar a imagem, evitar reanálise, chamar o modelo, aplicar a regra e guardar.</summary>
public sealed class ServicoDeInspecao(
    InspetorVisual inspetor,
    RegrasDeEpi regras,
    RepositorioDeInspecoes repositorio,
    IOptions<OpcoesDeVisao> opcoes,
    TimeProvider relogio)
{
    public async Task<ResultadoDaInspecao> InspecionarAsync(string? area, string? camera, byte[] bytes, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(area) || !regras.AreaExiste(area))
            return new(null, false, new(400, $"Informe a área. Áreas configuradas: {string.Join(", ", regras.Areas)}."));

        var (imagem, erro) = ValidadorDeImagem.Validar(bytes, opcoes.Value);
        if (imagem is null)
            return new(null, false, erro);

        // Câmera parada manda a mesma foto várias vezes: não pague duas vezes pela mesma análise
        if (repositorio.BuscarRecente(imagem.Sha256, area) is { } anterior)
            return new(anterior, true, null);

        var analise = await inspetor.AnalisarAsync(imagem, area, ct);
        var parecer = regras.Decidir(area, imagem, analise);

        var inspecao = new Inspecao(
            Guid.NewGuid(), area, camera, relogio.GetUtcNow(), imagem.Sha256, imagem.Largura, imagem.Altura,
            parecer.Decisao, parecer.Motivos, parecer.ResultadoValidado,
            analise.TokensDeEntrada, analise.TokensDeSaida, Math.Round(analise.Duracao.TotalMilliseconds));

        repositorio.Salvar(inspecao, imagem.Bytes, imagem.MediaType);
        return new(inspecao, false, null);
    }
}
