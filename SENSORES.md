# Temperaturas e fans — PC Monitor 2.1.0

O coletor adicional lê sensores compatíveis por meio da biblioteca oficial LibreHardwareMonitor 0.9.6 e do driver assinado PawnIO 2.2.0. Não altera curvas de ventilação, PWM, voltagens ou limites do hardware. A cobertura depende da placa-mãe e dos dispositivos.

## Uso

Abra **Temperaturas e fans** no painel. As leituras são atualizadas aproximadamente a cada cinco segundos. O coletor roda separado da interface, com permissões administrativas, na conta do usuário. O painel e o MCP continuam funcionando sem ele e indicam quando a fonte está indisponível ou atrasada.

Os nomes genéricos como Fan #1 e Temperature #3 vêm do controlador. Eles não identificam automaticamente qual conector é CPU_FAN, bomba ou fan do gabinete. Um conector sem fan pode informar zero RPM. Uma GPU com parada automática também pode informar zero RPM normalmente.

## Alertas

- Temperatura sustentada: CPU a partir de 90 °C, núcleo da GPU a partir de 85 °C e sensores de discos a partir de 70 °C. Esses valores são avisos heurísticos ajustáveis, não especificações de defeito do fabricante. Temperaturas internas de SSD podem diferir da temperatura composta.
- Parada sob calor: um fan que já registrou rotação passa a zero enquanto a CPU está a pelo menos 80 °C (fans da placa-mãe) ou o núcleo da GPU está a pelo menos 75 °C (fans da mesma GPU).
- Para fans que devem continuar girando mesmo sem temperatura alta, marque **Alertar se parar**. A seleção é salva imediatamente. A rotação precisa ter sido observada na execução atual do monitor.
- Um sensor selecionado que desaparece gera um aviso de leitura ausente, não uma afirmação de que o fan parou.
- Os avisos de temperatura/parada exigem 30 segundos por padrão. Esse intervalo e os limites ficam em **Preferências**. Uma leitura repetida ou antiga não completa o intervalo de evidência. Avisos repetidos para o mesmo sensor/componente têm intervalo de cinco minutos.
- Se a fonte que estava funcionando ficar indisponível, isso também é registrado. Os alertas não desligam o computador e não substituem as proteções térmicas do firmware.

Temperaturas máximas de CPU são agrupadas por componente para evitar um aviso para cada núcleo. Campos como distância até TjMax, temperatura de aviso e temperatura crítica do dispositivo não são tratados como temperaturas atuais. Hotspot da GPU é exibido, mas não usa o limite de aviso do núcleo da GPU. Sensores genéricos da placa-mãe são exibidos sem limite automático, pois a identificação física pode ser ambígua.

## Dados e MCP

O coletor grava atomicamente `sensors-current.json` na pasta de dados do monitor. O arquivo contém nomes de componentes/sensores, valores em °C/RPM, estado, sequência e horário UTC. Ele não envia dados à rede. As leituras passam a integrar os logs de métricas, as exportações e `get_metrics`/`get_history`; os alertas aparecem em `get_incidents`.

Leituras com mais de 20 segundos ficam antigas e não geram alertas térmicos ou de parada. `null` e “—” representam indisponibilidade; zero RPM é um valor diferente.

## Compilação e dependências

Compile o núcleo e a interface normalmente. Para incluir o coletor, extraia o ZIP oficial LibreHardwareMonitor 0.9.6 e execute:

```powershell
.\build.ps1 -SensorsDependency 'C:\caminho\LibreHardwareMonitor-0.9.6'
```

O resultado do coletor fica em `sensors/PCMonitor.Sensors.exe`, junto das bibliotecas necessárias. O driver PawnIO deve ser instalado pelo instalador oficial com assinatura digital válida. A instalação local pode registrar uma tarefa de logon **PCMonitor Hardware Sensors**, na conta do usuário e com privilégios elevados, para iniciar o coletor sem depender da janela do painel. Não há serviço executado como SYSTEM.

Para uma leitura isolada, execute como administrador:

```powershell
.\sensors\PCMonitor.Sensors.exe --once --data-dir 'C:\pasta-isolada'
```

Fontes oficiais e licenças: [LibreHardwareMonitor 0.9.6](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/v0.9.6), [PawnIO.Setup 2.2.0](https://github.com/namazso/PawnIO.Setup/releases/tag/2.2.0). A biblioteca LibreHardwareMonitor permanece sem modificações, sob MPL-2.0 e os avisos de terceiros distribuídos no pacote.

## Configurar em outro computador
Extraia o pacote inteiro. No painel, abra Temperaturas e fans e clique em Configurar coletor de sensores. A ação solicita elevação e executa Install-Sensors.ps1 -InstallDriver: instala o PawnIO oficial apenas se estiver ausente, verifica SHA256 e assinatura e configura a tarefa elevada de logon na sua conta. A janela principal continua sem exigir elevação. Não desative proteções do Windows para disponibilizar sensores.
Consultas get_history com muitos sensores reduzem a quantidade de registros para respeitar o limite de tamanho da resposta. response_size_limited informa essa redução; a cobertura e matched_samples continuam explícitos.
