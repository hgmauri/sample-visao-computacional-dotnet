# sample-visao-computacional-dotnet

Visão computacional com **.NET 10**, **Microsoft.Extensions.AI** e um modelo multimodal do **Microsoft Foundry** (gpt-5.4-mini). O exemplo inspeciona o uso de EPI (capacete, colete, óculos e luvas) em fotos de câmeras de obra e decide se a cena está conforme, não conforme ou se precisa de um humano.

Artigo completo: [Visão computacional com Microsoft Foundry e .NET: inspeção de EPI do upload à revisão humana](https://henriquemauri.net/visao-computacional-com-microsoft-foundry-e-dotnet/)

## Por que um modelo multimodal e não o Image Analysis

O Image Analysis (Azure Vision) e o Custom Vision serão aposentados em **25/09/2028**. Para cenários como este, a Microsoft aponta os modelos GPT do Foundry e o Content Understanding como caminho. O artigo compara as opções.

## Arquitetura

```
Câmera ──multipart──► POST /inspecoes
                        │ 1. valida tipo pelos bytes, tamanho e dimensões (sem biblioteca de imagem)
                        │ 2. mesma foto na mesma área? devolve do cache
                        ▼
                    InspetorVisual ──► Microsoft Foundry (gpt-5.4-mini, imagem + prompt)
                        │                 resposta obrigatoriamente no JSON Schema de ResultadoDoModelo
                        ▼
                    RegrasDeEpi: valida o que o modelo devolveu e aplica o EPI exigido por área
                        │
          ┌─────────────┼───────────────────┐
      Conforme     NaoConforme        RevisaoHumana ──► GET /revisao ──► POST /revisao/{id}
                                                                              │
                                                    GET /metricas ◄───────────┘ (revisão vira gabarito)
```

| Projeto | O que faz |
|---------|-----------|
| `src/InspecaoEpi` | API: upload, validação da imagem, chamada ao modelo, regras, revisão humana, métricas e imagem anotada em SVG |
| `src/Cenarios` | 22 cenários de ponta a ponta com PNGs gerados no próprio teste |

## O que está implementado

| Tema | Onde |
|------|------|
| Imagem para o modelo com `DataContent` e nível de detalhe (`detail`) | `Visao/InspetorVisual.cs` |
| Saída estruturada com JSON Schema (`GetResponseAsync<T>`) | `Visao/InspetorVisual.cs`, `Visao/ResultadoDoModelo.cs` |
| Prompt restrito a EPI, sem identificar pessoas | `Visao/PromptDeInspecao.cs` |
| Tipo real do arquivo pelos bytes, tamanho e dimensões de PNG, JPEG e WebP | `Imagens/ValidadorDeImagem.cs` |
| Nunca confiar no modelo: caixa fora da imagem, confiança fora de 0..1 | `Regras/RegrasDeEpi.Validar` |
| EPI exigido por área e limiar de confiança na configuração | `appsettings.json`, `Regras/RegrasDeEpi.cs` |
| "Não visível" não é "ausente": vai para revisão, não vira multa | `Regras/RegrasDeEpi.Decidir` |
| Resposta inválida ou timeout do modelo não derruba a API | `Visao/InspetorVisual.cs` |
| Cache por hash: câmera parada não paga duas vezes | `Inspecoes/RepositorioDeInspecoes.cs` |
| Limite de inspeções por minuto (custo) | `Program.cs` (`AddRateLimiter`) |
| Retenção: a imagem é apagada, o resultado fica (LGPD) | `RepositorioDeInspecoes.ApagarImagensVencidas` |
| Revisão humana e métricas de concordância | `Program.cs` (`/revisao`), `Inspecoes/Metricas.cs` |
| Imagem anotada sem biblioteca de imagem | `Imagens/AnotadorSvg.cs` |
| Foundry sem chave (Entra ID) | `Infra/Foundry.cs` |

## Como rodar (sem Azure)

Sem `Foundry:Endpoint`, a API usa um modelo simulado que lê um marcador gravado nos PNGs de teste.

```bash
bash scripts/subir.sh              # Linux/macOS (ou: pwsh scripts/subir.ps1)
dotnet run --project src/Cenarios  # em outro terminal
```

Saída esperada (resumida):

```
OK   Todos com EPI na obra: Conforme  [Conforme, 2 pessoas]
OK   Pessoa sem capacete: NaoConforme com o motivo  [Pessoa 2 sem capacete.]
OK   Sem óculos na obra geral: Conforme (óculos não é exigido ali)  [Conforme]
OK   Sem óculos no corte e solda: NaoConforme  [Pessoa 1 sem óculos de proteção.]
OK   Confiança baixa: RevisaoHumana  [Confiança 0.52 abaixo do limiar 0.75.]
OK   De costas no corte e solda: óculos não visível vai para revisão, não vira falta
OK   Modelo responde fora do formato: RevisaoHumana, sem erro 500
OK   Mesma foto de novo: devolve do cache sem chamar o modelo  [deCache=true, chamadas 12 -> 12]
OK   Arquivo que não é imagem (mesmo com nome .png): 415
...
22/22 cenários passaram.
```

## Como rodar com o Microsoft Foundry

Passo a passo em [docs/configurar-foundry.md](docs/configurar-foundry.md). Resumo:

```bash
az login
cd src/InspecaoEpi
dotnet user-secrets init
dotnet user-secrets set Foundry:Endpoint https://SEU-RECURSO.services.ai.azure.com/
dotnet user-secrets set Foundry:Deployment gpt-5.4-mini
dotnet run
```

Teste com uma foto sua:

```bash
curl -s -H "X-Api-Key: API-KEY-FALSA-SO-PARA-DEMO" \
  -F area=obra-geral -F camera=cam-01 -F imagem=@foto.jpg \
  http://localhost:5600/inspecoes
```

A imagem anotada fica em `GET /inspecoes/{id}/anotada.svg` (abra no navegador).

## Endpoints

| Método | Rota | Descrição |
|--------|------|-----------|
| POST | `/inspecoes` | Multipart: `imagem`, `area`, `camera` |
| GET | `/inspecoes/{id}` | Resultado da inspeção |
| GET | `/inspecoes/{id}/anotada.svg` | Foto com as caixas e os motivos |
| GET | `/revisao` | Fila de revisão humana |
| POST | `/revisao/{id}` | `{ "decisao": "Conforme" \| "NaoConforme", "revisor": "...", "comentario": "..." }` |
| GET | `/metricas` | Concordância com o revisor, falsos alarmes, não conformidades perdidas e tokens |
| GET | `/saude` | Sem chave: status e modelo em uso |

Todas as rotas, menos `/saude`, exigem o cabeçalho `X-Api-Key`.

## Avisos

- A chave em `appsettings.json` é falsa e serve só para a demonstração. Em produção, use Key Vault e Managed Identity.
- O repositório em memória é só para o exemplo. Em produção, banco para o resultado e Blob Storage com regra de ciclo de vida para as imagens.
- Inspeção automática de EPI envolve imagem de pessoas: defina base legal, aviso aos trabalhadores e retenção com o jurídico antes de ligar em produção.

## Licença

MIT
