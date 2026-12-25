# BateriaTray

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="imagens/capa-escuro.png">
  <img src="imagens/capa-claro.png" alt="Painel do BateriaTray aberto acima da barra de tarefas, com o mouse em 85% e o fone em 64%, carregando">
</picture>

Mostra a bateria do mouse, do fone e do teclado sem fio direto na barra de tarefas do Windows, sem precisar abrir o programa de cada marca.

**[Baixar o instalador](https://github.com/oDaniloVelico/BateriaTray/releases/latest/download/BateriaTray-Setup.exe)** (2,8 MB, para Windows 10 e 11; testado só no 11)

O instalador não pede administrador. Como ele não tem assinatura digital, o Windows pode mostrar um aviso na primeira vez: clique em **Mais informações** e depois em **Executar assim mesmo**.

## O que ele faz

- **Widget na barra de tarefas:** a porcentagem de cada aparelho fica sempre à vista e some quando você abre algo em tela cheia.
- **Painel ao clicar:** um cartão por aparelho, que se enche de cor até o nível da bateria.
- **Aviso de bateria fraca:** uma notificação quando algum aparelho chega a 15%.
- **Tema do Windows:** acompanha o claro, o escuro e o alto contraste.

![O painel nos temas escuro e claro, com um mouse de bateria fraca, um fone desligado e um teclado carregando](imagens/estados.png)

## Aparelhos

| Marca | O que ele lê | Testado em aparelho real |
| --- | --- | --- |
| Logitech | Mouses e teclados sem fio com receptor USB (HID++ 2.0) | Sim, no PRO X2 SUPERSTRIKE |
| HyperX | Cloud III Wireless | Sim |
| Razer | Mouses sem fio, como DeathAdder, Viper, Basilisk, Naga e Cobra | Ainda não |
| Redragon | M913, M916 PRO e M999 | Ainda não |
| Attack Shark | X3, X6, X11 e R1 | Ainda não |
| VXE | R1 | Ainda não |
| JBL | Quantum 360 e 650 | Ainda não |
| Bluetooth | Aparelhos que já informam a bateria ao Windows | Ainda não |
| Outros fones | Corsair, SteelSeries, Sony e os demais lidos pelo [HeadsetControl](https://github.com/Sapd/HeadsetControl) | Ainda não |

As linhas com "Ainda não" seguem protocolos já publicados e passaram em testes com respostas simuladas. Se você tem um desses aparelhos, [conte se funcionou](https://github.com/oDaniloVelico/BateriaTray/issues). A opção **Diagnóstico**, na engrenagem do painel, grava um arquivo com o que cada aparelho respondeu, e ele ajuda bastante.

## Decisões

**Nada além do que o Windows já tem.** O programa é feito em C# com Windows Forms e .NET Framework 4, que já vêm no sistema. O executável tem cerca de 120 KB. Com o painel fechado, medi 24 MB de memória e nenhum uso de processador em 4 segundos.

**Todas as posições do receptor de uma vez.** O receptor da Logitech tem 6 posições, e as vazias não respondem. Perguntar uma por uma gastava o tempo de espera de cada uma. Agora o programa pergunta a todas juntas e espera uma vez só: a leitura do mouse caiu de 3,5 s para 0,6 s.

**Mouse parado não é mouse desligado.** Para economizar energia, o mouse para de responder depois de um tempo. Por isso o programa tenta de novo antes de mostrar o aparelho em cinza, junto com a última leitura.

**Só leitura, sem internet.** O programa só fala com aparelhos que reconhece, envia apenas pedidos de leitura e não acessa a rede.

**Uma marca não derruba a outra.** Cada marca é lida em separado. Se uma falhar, as outras continuam aparecendo.

## Gerar a partir do código

O compilador já vem no Windows. Só o instalador precisa do [Inno Setup 6](https://jrsoftware.org/isinfo.php):

```powershell
winget install JRSoftware.InnoSetup
```

Depois, na pasta do projeto:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

| Arquivo | O que tem |
| --- | --- |
| `BateriaTray.cs` | Acesso USB, Logitech, HyperX Cloud III, widget e avisos |
| `Aparelhos.cs` | As outras marcas |
| `Painel.cs` | O painel, o menu e as cores dos temas |
| `BateriaTray.iss` | O instalador |

## Licença

O código do BateriaTray usa a [licença MIT](LICENSE).

O instalador inclui o [HeadsetControl](https://github.com/Sapd/HeadsetControl) 4.4.0, de Sapd e colaboradores. Ele é um programa separado, sem modificações, com [licença GPL v3](terceiros/headsetcontrol-LICENSE.txt).

As marcas citadas pertencem aos seus donos. Este projeto não tem ligação com elas.
