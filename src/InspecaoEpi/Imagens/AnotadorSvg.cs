using System.Globalization;
using System.Security;
using System.Text;
using InspecaoEpi.Inspecoes;
using InspecaoEpi.Regras;
using InspecaoEpi.Visao;

namespace InspecaoEpi.Imagens;

/// <summary>
/// Desenha as caixas por cima da foto sem biblioteca de imagem: um SVG com a foto embutida.
/// Abre em qualquer navegador e serve para o revisor conferir o que o modelo viu.
/// </summary>
public static class AnotadorSvg
{
    public static string Gerar(Inspecao inspecao, byte[] imagem, string mediaType, IReadOnlyList<string> episExigidos)
    {
        var w = inspecao.Largura;
        var h = inspecao.Altura;
        var fonte = Math.Max(14, w / 45);
        var sb = new StringBuilder();
        var c = CultureInfo.InvariantCulture;

        sb.Append(c, $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {w} {h}\" width=\"{w}\" height=\"{h}\">");
        sb.Append(c, $"<image href=\"data:{mediaType};base64,{Convert.ToBase64String(imagem)}\" width=\"{w}\" height=\"{h}\"/>");

        foreach (var pessoa in inspecao.Resultado?.Pessoas ?? [])
        {
            var faltas = episExigidos.Where(e => RegrasDeEpi.StatusDe(pessoa, e) == StatusDoEpi.Ausente).Select(RegrasDeEpi.Nome).ToList();
            var duvidas = episExigidos.Where(e => RegrasDeEpi.StatusDe(pessoa, e) == StatusDoEpi.NaoVisivel).ToList();
            var cor = faltas.Count > 0 ? "#D92D20" : duvidas.Count > 0 ? "#F79009" : "#12B76A";
            var rotulo = faltas.Count > 0 ? $"P{pessoa.Numero}: sem {string.Join(", ", faltas)}" : duvidas.Count > 0 ? $"P{pessoa.Numero}: conferir" : $"P{pessoa.Numero}: ok";
            var b = pessoa.Caixa;

            sb.Append(c, $"<rect x=\"{b.X}\" y=\"{b.Y}\" width=\"{b.Largura}\" height=\"{b.Altura}\" fill=\"none\" stroke=\"{cor}\" stroke-width=\"{Math.Max(3, w / 300)}\"/>");
            sb.Append(c, $"<rect x=\"{b.X}\" y=\"{Math.Max(0, b.Y - fonte - 8)}\" width=\"{rotulo.Length * fonte * 0.6 + 12:0}\" height=\"{fonte + 8}\" fill=\"{cor}\"/>");
            sb.Append(c, $"<text x=\"{b.X + 6}\" y=\"{Math.Max(fonte, b.Y - 6)}\" font-family=\"sans-serif\" font-size=\"{fonte}\" fill=\"#fff\">{SecurityElement.Escape(rotulo)}</text>");
        }

        sb.Append(c, $"<text x=\"12\" y=\"{h - 12}\" font-family=\"sans-serif\" font-size=\"{fonte}\" fill=\"#fff\" stroke=\"#000\" stroke-width=\"0.6\">{SecurityElement.Escape($"{inspecao.Decisao} | {inspecao.Area}")}</text>");
        sb.Append("</svg>");
        return sb.ToString();
    }
}
