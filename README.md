# Zelo

O Zelo ajuda a cuidar do Windows: mostra o que está a tornar o PC lento, liberta espaço, repara problemas e revê a segurança e a privacidade. É gratuito, de código aberto e em português de Portugal.

[**Transferir a versão mais recente**](https://github.com/LuisPauloVFernandes/zelo/releases/latest)

![Página Limpeza do Zelo, com os itens que se podem limpar e o espaço que ocupam](docs/limpeza.png)

- **Explica antes de agir.** Diz o que cada opção faz e o que se perde. A limpeza e as correções pedem sempre confirmação.
- **Dá para voltar atrás.** As correções, as regras da firewall e as opções de privacidade podem ser anuladas. A limpeza não, e o Zelo avisa.
- **Não recolhe dados.** Não tem conta, publicidade nem telemetria.
- **Não promete milagres.** A pontuação só desce por problemas reais, e o Zelo diz quando uma limpeza não torna o PC mais rápido.

## Usar

Corra `Zelo-Instalador-VERSÃO.exe`, que está em [Releases](https://github.com/LuisPauloVFernandes/zelo/releases). Instala em `C:\Program Files\Zelo`, cria o atalho no menu Iniciar e pode ser removido nas Definições do Windows. Também pode abrir o `Zelo.exe` diretamente, sem instalar.

O instalador não tem assinatura digital, por isso o Windows pode mostrar um aviso do SmartScreen. Requer o Windows 11 ou o Windows 10 (1903 ou mais recente), que já incluem tudo o que a aplicação usa.

| Página | O que faz |
| --- | --- |
| **Início** | Espaço em disco e resumo da manutenção. «Verificar tudo» só lê informações. |
| **Desempenho** | Pontuação, processador e memória em tempo real, recomendações, modo de energia e programas que gastam mais memória. |
| **Diagnóstico** | Procura erros dos últimos 14 dias nos registos do Windows, resolve alguns automaticamente e grava até 2 minutos de atividade para encontrar a causa de uma lentidão. Nada sai do PC. |
| **Arranque** | Liga e desliga programas que abrem com o Windows. |
| **Limpeza** | Temporários, registos e relatórios de erros, cache de navegadores, aplicações, ferramentas de programação, IA e jogos, Reciclagem, atalhos sem destino, rastros de privacidade e componentes antigos do Windows. |
| **Programas** | Lista os programas instalados e abre o desinstalador de cada um. |
| **Ficheiros** | Encontra ficheiros com mais de 100 MB e cópias iguais com mais de 1 MB, e envia os escolhidos para a Reciclagem. |
| **Atualizações** | Procura e instala versões novas dos programas através do winget. |
| **Reparação** | Corre o DISM e o SFC pela ordem certa, procura erros nos discos, otimiza-os (TRIM nos SSD) e limpa a cache de rede. |
| **Registo e sistema** | Retira do registo referências a ficheiros que já não existem e revê segurança, SysMain, rede, serviços e tarefas agendadas. |
| **Firewall** | Mostra os programas que aceitam ligações de outros computadores e desativa as regras escolhidas. |
| **Privacidade** | Dez opções da sua conta contra publicidade e recolha de dados. |
| **O meu PC** | Windows, processador, memória, placa gráfica e saúde dos discos. «Copiar resumo» não inclui nomes nem números de série. |
| **Histórico** | O que a aplicação alterou neste PC. |

## Pontuação

Começa em 100 e desce só por problemas encontrados no PC. Usar o Zelo, por si, não dá pontos.

| Problema | Desconto |
| --- | --- |
| Disco com falhas / com avisos | 50 / 30 |
| Sem antivírus | 30 |
| Firewall desligada; menos de 10% livre no disco do Windows | 15 cada |
| Memória abaixo da velocidade anunciada; memória quase cheia; modo de poupança; mais de 5 programas no arranque | 10 cada |
| Ligado há 7 dias ou mais; reinício pendente; programas por atualizar; 1 GB ou mais por limpar | 5 cada |

## Segurança

- Corre sem permissões de administrador. Só as pede quando clica em «Reabrir como administrador».
- A limpeza só trabalha em pastas fixas, definidas em `src\Limpeza.cs`, e nunca segue atalhos de pastas.
- Nos ficheiros temporários, só apaga o que tem mais de 24 horas. Os ficheiros em uso são ignorados.
- A cache de um navegador ou de uma aplicação só é limpa com o programa fechado.
- Os rastros de privacidade, a Reciclagem e as ferramentas do Windows nunca vêm marcados.
- Ficam de fora, de propósito: Prefetch, cache de compatibilidade e de certificados, e bases de dados dos navegadores. Ganha-se pouco ou nada, e o arranque pode ficar mais lento ou os dados danificados.
- A limpeza não pode ser anulada, por isso pede sempre confirmação.
- O arranque usa a mesma marca do Gestor de Tarefas: nada é apagado e pode voltar a ligar tudo.
- Nos duplicados, fica sempre pelo menos uma cópia. Os ficheiros são confirmados outra vez antes de apagar, e os que só estão na nuvem são ignorados.
- A privacidade guarda o valor original em `HKCU\Software\Zelo` e repõe-no ao desligar a proteção.
- As correções do Diagnóstico pedem confirmação e permissão. O estado anterior fica em `HKLM\SOFTWARE\Zelo\Anular`, e «Anular correções» repõe-no.
- Em «Registo e sistema», as definições do Windows que são uma escolha vêm como opcionais e nunca marcadas. O estado anterior fica em `SOFTWARE\Zelo\AnularSistema` (em HKLM e HKCU), e «Anular alterações» repõe-no.
- Na Firewall, as regras são desativadas e não apagadas. As do Windows e da loja não são alteradas, e «Voltar a ativar» repõe as que o Zelo desativou (`HKLM\SOFTWARE\Zelo\AnularFirewall`).
- Não recolhe dados. Só o winget e a reparação do Windows (DISM) usam a internet.

O histórico e o tema ficam em `%LOCALAPPDATA%\Zelo`.

## Compilar e testar

Não é preciso instalar nada: usa o compilador do .NET Framework 4.8 que vem com o Windows.

```powershell
powershell -ExecutionPolicy Bypass -File .\compilar.ps1 -Testar
```

Para criar o instalador em `dist`, junte `-Instalador`.

Os testes só mexem numa pasta temporária própria e na chave `HKCU\Software\ZeloTestes`, que apagam no fim. Cada execução deixa também um ficheiro de teste de 2 MB, `b.bin`, na Reciclagem. Pode compilar com o Zelo aberto; a versão nova só se vê ao reabri-lo.

O compilador do Windows só aceita C# 5: não use `$"..."`, `?.` nem outras novidades da linguagem.

| Ficheiro | Conteúdo |
| --- | --- |
| `src\Janela.xaml` | Desenho das páginas e todos os estilos |
| `src\Janela.cs`, `JanelaPaginas.cs`, `JanelaDesempenho.cs`, `JanelaDiagnostico.cs`, `JanelaSistema.cs`, `JanelaReparacao.cs` | Comportamento da interface e cores dos temas |
| `src\Limpeza.cs`, `LimpezaExtra.cs`, `Arranque.cs`, `Atualizacoes.cs`, `InfoPC.cs`, `Ficheiros.cs`, `Programas.cs`, `Privacidade.cs`, `Desempenho.cs`, `Diagnostico.cs`, `Correcoes.cs`, `Manutencao.cs`, `Reparacao.cs`, `Firewall.cs` | Lógica de cada página |
| `src\Base.cs` | Formatos, histórico e preferências |
| `instalador\Instalador.cs` | Instalador e desinstalador |
| `testes\Testes.cs` | Testes |

## Licença

[MIT](LICENSE): pode usar, alterar e partilhar o Zelo, desde que mantenha o aviso de direitos de autor. É fornecido sem garantia.

Várias páginas foram inspiradas nas funções do [Kudu](https://github.com/AdventDevInc/kudu) (também MIT), sem usar o seu código.
