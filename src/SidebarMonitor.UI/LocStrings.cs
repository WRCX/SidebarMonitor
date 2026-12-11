namespace SidebarMonitor.UI;

/// <summary>
/// Spanish → English translations for every user-facing UI string, keyed by the exact Spanish
/// literal passed to <see cref="Loc.T"/>. A key missing here falls back to the Spanish text. Keep
/// composite-format placeholders (<c>{0}</c>, <c>{0:F1}</c>) identical between the two languages.
/// </summary>
internal static class LocStrings
{
    public static readonly Dictionary<string, string> En = new(StringComparer.Ordinal)
    {
        // ── Section titles (main panel) ───────────────────────────────────────────────────────
        ["MEMORIA"] = "MEMORY",
        ["RED"] = "NETWORK",
        ["DISCOS"] = "DISKS",
        ["PROCESOS"] = "PROCESSES",
        ["JUEGO"] = "GAME",
        ["{0} reales · frame-gen"] = "{0} real · frame-gen",
        // CPU / GPU / DOCKER / WSL read the same in both languages.

        // ── Tray + top-level menu ─────────────────────────────────────────────────────────────
        ["Abrir SidebarMonitor"] = "Open SidebarMonitor",
        ["Mostrar / ocultar"] = "Show / hide",
        ["Salir"] = "Quit",
        ["Ajustes…"] = "Settings…",
        ["Secciones"] = "Sections",
        ["Minimizar a pestaña"] = "Minimize to tab",
        ["Ocultar (queda en la bandeja)"] = "Hide (stays in tray)",

        // ── Main panel: status / captions ─────────────────────────────────────────────────────
        ["esperando al agente…"] = "waiting for agent…",
        ["Módulos de memoria"] = "Memory modules",
        ["Versión de SidebarMonitor (UI). Debe coincidir con la del agente/helper instalados."]
            = "SidebarMonitor (UI) version. Must match the installed agent/helper.",
        ["proceso"] = "process",
        ["nombre            CPU  RAM"] = "name              CPU  RAM",
        ["· no disponible / no responde"] = "· unavailable / not responding",
        ["· leyendo…"] = "· reading…",
        ["GHz medio"] = "GHz avg",
        ["GHz mediana"] = "GHz median",
        ["GHz máx"] = "GHz max",
        ["agente desfasado"] = "agent outdated",
        ["agente parado ({0:F0} s)"] = "agent stopped ({0:F0} s)",
        ["sin helper (reintentando…)"] = "no helper (retrying…)",
        [" (mejor núcleo)"] = " (best core)",
        [" (límite SMU)"] = " (SMU limit)",
        ["Hay otros usuarios con la sesión iniciada en este PC: {0}.\n\nSidebarMonitor se instala por equipo, así que la actualización afecta a todos: su barra se cerrará y volverá al reconectar o desbloquear su sesión (o al iniciar sesión de nuevo).\n\n¿Actualizar a {1} de todas formas?"]
            = "Other users are logged in on this PC: {0}.\n\nSidebarMonitor is installed per machine, so updating affects everyone: their sidebar will close and come back when they reconnect or unlock their session (or log in again).\n\nUpdate to {1} anyway?",
        ["⚠ throttle térmico"] = "⚠ thermal throttle",
        ["térm {0:F0}%"] = "therm {0:F0}%",
        ["sin interfaz activa"] = "no active interface",
        ["· ETW para ver el tráfico por proceso"] = "· ETW to see per-process traffic",
        ["actividad {0:F0} %"] = "activity {0:F0} %",
        ["R {0,-6} W {1,-6} cola {2:F2}"] = "R {0,-6} W {1,-6} queue {2:F2}",
        ["{0} procesos · {1} threads"] = "{0} processes · {1} threads",
        ["cont."] = "cont.",
        ["proc."] = "proc.",
        ["POT"] = "PWR",
        ["CORR"] = "CUR",
        ["TÉRM"] = "THRM",
        ["throttle: {0}"] = "throttle: {0}",
        ["cerca de throttle: {0}"] = "near throttle: {0}",
        ["sin throttle"] = "no throttle",

        // ── Core rows / tooltips ──────────────────────────────────────────────────────────────
        ["Core {0}"] = "Core {0}",
        ["  {0:F1}% uso"] = "  {0:F1}% usage",
        ["   ★ mejor núcleo"] = "   ★ best core",
        ["   ◆ 2º mejor"] = "   ◆ 2nd best",
        ["C0 (despierto) {0:F0}%"] = "C0 (awake) {0:F0}%",
        ["sin atribución"] = "no attribution",
        ["lanza el helper ETW para ver qué proceso lo ocupa"]
            = "launch the ETW helper to see which process owns it",
        ["ahora"] = "now",
        ["hace {0:F0} s"] = "{0:F0}s ago",
        ["Total {0}%"] = "Total {0}%",
        ["VRAM por proceso"] = "VRAM by process",
        ["RAM en uso {0}"] = "RAM in use {0}",
        ["otros {0}%"] = "others {0}%",
        ["núcleo {0} · caché {1} · por escribir {2} · procesos {3}"] = "kernel {0} · cache {1} · to write {2} · processes {3}",
        ["núcleo: pools {0} · tablas de páginas {1} · drivers {2} · metadatos {3} · pilas {4}"] = "kernel: pools {0} · page tables {1} · drivers {2} · metadata {3} · stacks {4}",
        ["DLL y archivos mapeados  {0}"] = "DLLs and mapped files  {0}",
        ["en RAM una sola vez, aunque los usen varios procesos"] = "in RAM once, however many processes use them",
        ["memoria compartida entre procesos  {0}"] = "memory shared between processes  {0}",
        ["páginas grandes y AWE  {0}"] = "large pages and AWE  {0}",
        ["sin clasificar  {0}"] = "unclassified  {0}",
        ["sin desglosar  {0}"] = "not broken down  {0}",
        ["DLL, memoria compartida y parte del núcleo: desglosarlo necesita el helper"] = "DLLs, shared memory and part of the kernel: breaking it down needs the helper",
        ["más procesos  {0}"] = "more processes  {0}",
        ["y {0} procesos más  {1}"] = "and {0} more processes  {1}",
        ["Módulo"] = "Module",

        // ── Core colour palettes ──────────────────────────────────────────────────────────────
        ["Arcoíris"] = "Rainbow",
        ["Contraste"] = "Contrast",
        ["Fríos"] = "Cool",
        ["Cálidos"] = "Warm",
        ["Pastel"] = "Pastel",

        // ── Settings: window + categories ─────────────────────────────────────────────────────
        ["SidebarMonitor — Ajustes"] = "SidebarMonitor — Settings",
        ["Apariencia"] = "Appearance",
        ["Memoria"] = "Memory",
        ["Red"] = "Network",
        ["Discos"] = "Disks",
        ["Refresco"] = "Refresh",
        ["Colocación"] = "Placement",
        ["Diagnóstico"] = "Diagnostics",

        // ── Settings: Appearance ──────────────────────────────────────────────────────────────
        ["Tamaño de todas las gráficas"] = "Size of all graphs",
        ["Alto por defecto de las gráficas. Cada una puede sobreescribirlo abajo."]
            = "Default graph height. Each one can override it below.",
        ["Pequeñas"] = "Small",
        ["Medianas"] = "Medium",
        ["Grandes"] = "Large",
        ["Enormes"] = "Huge",
        ["Alto por gráfica (sobreescribe el global)"] = "Height per graph (overrides the global)",
        ["Global"] = "Global",
        ["P"] = "S",
        ["G"] = "L",
        ["E"] = "XL",
        ["Auto-escala del eje Y"] = "Y-axis auto-scale",
        ["Ajusta cada eje al mín/máx de su ventana para ver el detalle cuando los valores son bajos."]
            = "Fits each axis to the min/max of its window to see detail when values are low.",
        ["Colores"] = "Colors",
        ["Colores de núcleos"] = "Core colors",
        ["Paleta para las barras por núcleo."] = "Palette for the per-core bars.",
        ["Colores de la gráfica"] = "Graph colors",
        ["Igual que las barras"] = "Same as the bars",
        ["Paleta para las líneas y mini-gráficas por núcleo. Independiente de las barras: en la gráfica superpuesta «Contraste» separa mucho mejor las líneas."]
            = "Palette for the per-core lines and mini-graphs. Independent of the bars: on the overlaid chart, «Contrast» separates the lines far better.",
        ["Gráfica total con el color del proceso"] = "Total graph in the process's colour",
        ["En el modo «Total», pinta la línea con el color del proceso que más CPU consume, en vez del azul fijo — así coincide con las barras por núcleo, que en ese modo también se colorean por proceso."]
            = "In «Total» mode, draws the line in the colour of the heaviest process instead of the fixed blue — matching the per-core bars, which colour by process in that mode too.",
        ["Tooltips"] = "Tooltips",
        ["Opacidad de tooltips"] = "Tooltip opacity",
        ["Transparencia del fondo de los tooltips (1 = opaco)."]
            = "Tooltip background transparency (1 = opaque).",
        ["Idioma"] = "Language",
        ["Idioma de la interfaz. Al cambiarlo se reinicia el panel."]
            = "Interface language. Changing it restarts the panel.",
        ["Dibujar el panel con"] = "Draw the panel with",
        ["«GPU» usa la gráfica de la pantalla donde está el panel. Si esa gráfica va saturada (un juego, un modelo de IA local), el panel se actualiza con retraso aunque los datos estén al día. «CPU» lo dibuja sin gráfica: no le afecta lo que haga la GPU y gasta muy poca CPU (algo más por escritorio remoto). La gráfica integrada no se puede elegir: WPF dibuja siempre con la de la pantalla. Al cambiarlo se reinicia el panel."]
            = "'GPU' uses the graphics card driving the screen the panel is on. When that card is saturated (a game, a local AI model), the panel updates late even though its data is current. 'CPU' draws it without the graphics card: whatever the GPU is doing no longer affects it, and it costs very little CPU (a bit more over Remote Desktop). The integrated GPU cannot be chosen: WPF always draws with the screen's card. Changing it restarts the panel.",
        ["Automático"] = "Automatic",
        ["Español"] = "Spanish",
        ["English"] = "English",

        // ── Settings: Sections ────────────────────────────────────────────────────────────────
        ["Muestra u oculta cada sección."] = "Show or hide each section.",
        ["Orden (arriba = primera)"] = "Order (top = first)",

        // ── Settings: Refresh ─────────────────────────────────────────────────────────────────
        ["0,5 s"] = "0.5 s",
        ["1 s"] = "1 s",
        ["2 s"] = "2 s",
        ["5 s"] = "5 s",
        ["Ritmo de muestreo por defecto. Reinicia el agente para muestrear al nuevo ritmo."]
            = "Default sampling rate. Restart the agent to sample at the new rate.",
        ["3 s"] = "3 s",
        ["Sensores de GPU"] = "GPU sensors",
        ["1 s (máx)"] = "1 s (max)",
        ["Cada cuánto se leen temperatura, vatios y frecuencias de la GPU. En portátiles con GPU NVIDIA, leerlos despierta la GPU dedicada, y hacerlo cada segundo es el grueso del consumo del agente (y gasta batería). La carga de GPU no se ve afectada. No puede ir más rápido que el global. Reinicia el agente."]
            = "How often the GPU temperature, watts and clocks are read. On laptops with an NVIDIA GPU, reading them wakes the discrete GPU, and doing it every second is the bulk of the agent's CPU (and drains battery). The GPU load graph is unaffected. Cannot go faster than the global rate. Restarts the agent.",
        ["Por sección (sobreescribe el global)"] = "Per section (overrides the global)",
        ["«Global» = seguir el ritmo de arriba. Útil para tener la CPU rápida y los discos lentos."]
            = "«Global» = follow the rate above. Useful for a fast CPU and slow disks.",

        // ── Settings: CPU ─────────────────────────────────────────────────────────────────────
        ["Gráfica principal"] = "Main graph",
        ["Una línea de uso total, líneas por núcleo superpuestas, o una mini-gráfica por núcleo en rejilla."]
            = "A single total-usage line, overlaid per-core lines, or one mini-graph per core in a grid.",
        ["Total"] = "Total",
        ["Superpuesta"] = "Overlaid",
        ["Separada"] = "Separate",
        ["Columnas (gráfica separada)"] = "Columns (separate graph)",
        ["Cuántas mini-gráficas por fila en el modo «Separada»."]
            = "How many mini-graphs per row in «Separate» mode.",
        ["Eje Y de las mini-gráficas"] = "Mini-graph Y-axis",
        ["Fijo 0-100 = todos los núcleos comparables de un vistazo. Autoescala = cada núcleo a su rango (detalle en núcleos ociosos, pero no comparable)."]
            = "Fixed 0-100 = all cores comparable at a glance. Auto-scale = each core to its range (detail on idle cores, but not comparable).",
        ["Fijo 0-100"] = "Fixed 0-100",
        ["Autoescala"] = "Auto-scale",
        ["Frecuencia mostrada (GHz)"] = "Frequency shown (GHz)",
        ["Qué agregado del reloj por núcleo se muestra arriba."]
            = "Which aggregate of the per-core clock is shown at the top.",
        ["Mejor"] = "Best",
        ["Media"] = "Mean",
        ["Mediana"] = "Median",
        ["Filas por núcleo"] = "Per-core rows",
        ["Mostrar frecuencia"] = "Show frequency",
        ["Mostrar temperatura"] = "Show temperature",
        ["Del SDK de AMD, o del PM_Table del SMU (PawnIO) en APUs móviles; colorea hacia rojo cerca del Tjmax."]
            = "From the AMD SDK, or the SMU PM_Table (PawnIO) on mobile APUs; shades toward red near Tjmax.",
        ["Posición de la métrica"] = "Metric position",
        ["Dónde va la frecuencia/temperatura en la fila."]
            = "Where the frequency/temperature goes in the row.",
        ["Dentro"] = "Inside",
        ["Al final"] = "At the end",
        ["Fuera"] = "Outside",
        ["Barra por núcleo"] = "Per-core bar",
        ["Uso de CPU"] = "CPU usage",
        ["Administrador de tareas = «Utilidad»: el trabajo hecho respecto a la frecuencia nominal; en los Intel híbridos (Core Ultra) llega al 100 % con carga parcial. Tiempo ocupado = el % del tiempo que la CPU no está libre, como HWiNFO; nunca se satura."]
            = "Task Manager = \"Utility\": work done relative to the nominal frequency; on Intel hybrid CPUs (Core Ultra) it reaches 100 % under a partial load. Busy time = the % of time the CPU is not idle, like HWiNFO; it never saturates.",
        ["Administrador de tareas"] = "Task Manager",
        ["Tiempo ocupado"] = "Busy time",
        ["Qué mide la barra: Uso (%Util), residencia C0 (despierto), ambas superpuestas, o uso + marca de C0. Funciona igual con cualquier gráfica principal."]
            = "What the bar measures: usage (%Util), C0 residency (awake), both overlaid, or usage + C0 tick. Works the same with any main graph.",
        ["Uso"] = "Usage",
        ["Combinada"] = "Combined",
        ["Uso+tick"] = "Usage+tick",
        ["Marcar núcleos dormidos"] = "Mark sleeping cores",
        ["Atenúa y etiqueta «sleep» los núcleos aparcados (C0≈0), como Ryzen Master."]
            = "Dims and labels «sleep» the parked cores (C0≈0), like Ryzen Master.",
        ["Modelo e indicadores"] = "Model and indicators",
        ["Modelo de CPU"] = "CPU model",
        ["Dónde mostrar el nombre del procesador."] = "Where to show the processor name.",
        ["No"] = "No",
        ["En título"] = "In title",
        ["Indicador de throttle (POT/CORR/TÉRM)"] = "Throttle indicator (PWR/CUR/THRM)",
        ["Qué tope duro frena el boost ahora. En AMD, del SDK/PawnIO (PPT/TDC/EDC); en Intel, de los bits de estado del MSR (térmico/potencia/corriente)."]
            = "Which hard cap is limiting boost now. On AMD, from the SDK/PawnIO (PPT/TDC/EDC); on Intel, from the MSR status bits (thermal/power/current).",
        ["Boost logrado / pico"] = "Boost achieved / peak",
        ["Frecuencia del mejor núcleo vs su pico de sesión."] = "Best core's frequency vs its session peak.",
        ["Mostrar VID (voltaje)"] = "Show VID (voltage)",
        ["Mostrar límites (PPT/TDC/EDC/térmico)"] = "Show limits (PPT/TDC/EDC/thermal)",

        // ── Settings: Memory ──────────────────────────────────────────────────────────────────
        ["Información de módulos"] = "Module info",
        ["Datos de los módulos de RAM leídos por WMI (SMBIOS), sin elevación."]
            = "RAM module data read via WMI (SMBIOS), no elevation.",
        ["Resumen"] = "Summary",
        ["Detalle"] = "Detail",
        ["Resumen: «2× 16 GiB DDR5-6000». Detalle: una línea por módulo con ranura, tamaño, tipo, frecuencia (MT/s), fabricante y part number. En cualquier caso el detalle está también en el tooltip."]
            = "Summary: «2× 16 GiB DDR5-6000». Detail: one line per module with slot, size, type, frequency (MT/s), manufacturer and part number. Either way the detail is also in the tooltip.",
        ["Unidades del uso"] = "Usage units",
        ["Binario (GiB, 1024) o decimal (GB, 1000) para el uso/total del sistema. El tamaño de los módulos va siempre en GiB (su tamaño real)."]
            = "Binary (GiB, 1024) or decimal (GB, 1000) for system usage/total. Module size is always in GiB (its real size).",
        ["Binario"] = "Binary",
        ["Decimal"] = "Decimal",

        // ── Settings: GPU ─────────────────────────────────────────────────────────────────────
        ["Mostrar"] = "Show",
        ["Qué GPU(s) ver. La integrada da carga, motores y uso por proceso; temperatura, vatios y VRAM solo si su driver los ofrece (AMD sí)."]
            = "Which GPU(s) to see. The integrated one gives load, engines and use by process; temperature, watts and VRAM only if its driver offers them (AMD's does).",
        ["Dedicada"] = "Discrete",
        ["Integrada"] = "Integrated",
        ["Ambas"] = "Both",
        ["Motores (mini-gráficas)"] = "Engines (mini-graphs)",
        ["Una mini-gráfica por motor: 3D, compute/ML, decode/encode…"]
            = "One mini-graph per engine: 3D, compute/ML, decode/encode…",
        ["Columnas de motores"] = "Engine columns",
        ["Cuántas mini-gráficas por fila."] = "How many mini-graphs per row.",
        ["Modelo de GPU"] = "GPU model",
        ["Dónde mostrar el nombre de la GPU primaria."] = "Where to show the primary GPU's name.",

        // ── Settings: Network ─────────────────────────────────────────────────────────────────
        ["Filas de procesos por ancho de banda"] = "Process rows by bandwidth",
        ["Número fijo de filas en la sección RED (fijo a propósito)."]
            = "Fixed number of rows in the NETWORK section (fixed on purpose).",
        ["Ninguna"] = "None",
        ["Unidades"] = "Units",
        ["Binario (KiB/MiB, 1024) o decimal (KB/MB, 1000)."] = "Binary (KiB/MiB, 1024) or decimal (KB/MB, 1000).",

        // ── Settings: Disks ───────────────────────────────────────────────────────────────────
        ["Ocultar discos virtuales"] = "Hide virtual disks",
        ["Ocultar discos extraíbles"] = "Hide removable disks",
        ["Ocultar disco del sistema"] = "Hide system disk",
        ["Unidades de las tasas"] = "Rate units",
        ["Binario (KiB/MiB) o decimal (KB/MB) para las velocidades de lectura/escritura. La capacidad va siempre en decimal (como se anuncian los discos)."]
            = "Binary (KiB/MiB) or decimal (KB/MB) for read/write speeds. Capacity is always decimal (as disks are advertised).",

        // ── Settings: Placement ───────────────────────────────────────────────────────────────
        ["Siempre encima"] = "Always on top",
        ["Anclado al borde"] = "Docked to edge",
        ["Anclado lo pega a un borde; flotante se arrastra por su cabecera."]
            = "Docked pins it to an edge; floating is dragged by its header.",
        ["Reservar espacio (empuja ventanas)"] = "Reserve space (pushes windows)",
        ["Solo anclado. Reserva la franja para que nada la tape; maximizar/snap se paran en su borde."]
            = "Docked only. Reserves the strip so nothing covers it; maximize/snap stop at its edge.",
        ["Borde izquierdo"] = "Left edge",
        ["Anclar al borde izquierdo en vez del derecho."] = "Dock to the left edge instead of the right.",
        ["Ignorar clics (pasan a través)"] = "Ignore clicks (pass through)",
        ["Los clics atraviesan el panel. Reactívalo desde la bandeja."]
            = "Clicks pass through the panel. Re-enable it from the tray.",
        ["Monitor"] = "Monitor",
        ["En qué pantalla vive el panel."] = "Which screen the panel lives on.",
        ["Ancho del panel"] = "Panel width",
        ["Ancho en píxeles (también se arrastra el borde interior)."]
            = "Width in pixels (you can also drag the inner edge).",

        // ── Settings: Diagnostics ─────────────────────────────────────────────────────────────
        ["Registrar a CSV"] = "Log to CSV",
        ["Graba una fila por muestra con las métricas elegidas abajo a %LOCALAPPDATA%\\SidebarMonitor\\logs. Se aplica al momento, también si se edita ui.json desde fuera."]
            = "Writes one row per sample with the metrics chosen below to %LOCALAPPDATA%\\SidebarMonitor\\logs. Applies at once, also when ui.json is edited from outside.",
        ["Métricas del CSV"] = "CSV metrics",
        ["Columnas que se graban. Cambiarlas con el registro activo empieza un archivo nuevo, porque cambia la cabecera. Las desactivadas por defecto (ventilador, limitador) son nuevas: los CSV de siempre no cambian."]
            = "Columns to record. Changing them while logging starts a new file, since the header changes. The ones off by default (fan, limiter) are new: the usual CSVs stay the same.",
        ["Uso y reloj de CPU"] = "CPU usage and clock",
        ["Potencia de CPU"] = "CPU power",
        ["Temperatura de CPU"] = "CPU temperature",
        ["Límites de CPU"] = "CPU limits",
        ["Limitador activo (throttling)"] = "Active limiter (throttling)",
        ["Ventilador"] = "Fan",
        ["Ventilador de GPU 0"] = "GPU 0 fan",
        ["Red (total)"] = "Network (total)",
        ["Disco (total)"] = "Disk (total)",
        ["Uso por núcleo"] = "Per-core usage",
        ["Reloj por núcleo"] = "Per-core clock",
        ["Temperatura por núcleo"] = "Per-core temperature",
        ["Residencia C0 por núcleo"] = "Per-core C0 residency",
        ["Batería"] = "Battery",
        ["Datos de depuración (overlay)"] = "Debug data (overlay)",
        ["Bajo el título: fabricante/modelo de CPU, versiones del contrato, estado del SDK/helper, cadencia y estado del CSV."]
            = "Under the title: CPU vendor/model, contract versions, SDK/helper status, cadence and CSV status.",
        ["Abrir carpeta de logs"] = "Open logs folder",
        ["FPS de juegos (PresentMon)"] = "Game FPS (PresentMon)",
        ["Mide FPS/frametime/1% low/latencia/stutter del juego en primer plano vía ETW (sin inyección). El helper lanza PresentMon solo cuando está activado."]
            = "Measures the foreground game's FPS/frametime/1% low/latency/stutter via ETW (no injection). The helper runs PresentMon only when enabled.",
        ["Sensores CPU avanzados (PawnIO)"] = "Advanced CPU sensors (PawnIO)",
        ["Lee la temperatura real (Tctl) del SMU vía el driver firmado PawnIO. Imprescindible en portátiles Ryzen (el SDK de AMD no lee APUs móviles); en escritorio afina la media de die al hotspot que muestra HWiNFO. Requiere PawnIO instalado (github.com/namazso/PawnIO)."]
            = "Reads the real temperature (Tctl) from the SMU via the signed PawnIO driver. Essential on Ryzen laptops (AMD's SDK can't read mobile APUs); on desktop it refines the die-average into the hotspot HWiNFO shows. Requires PawnIO installed (github.com/namazso/PawnIO).",
        ["Copiar diagnóstico de sensores"] = "Copy sensors diagnostics",
        ["Copia al portapapeles el estado de los sensores y lo que responde tu CPU, para pedir ayuda en GitHub. No envía nada por sí solo."]
            = "Copies the sensors state and what your CPU answers to the clipboard, to ask for help on GitHub. Nothing is sent automatically.",
        ["Sensores CPU (PawnIO)"] = "CPU sensors (PawnIO)",
        ["Lee la temperatura por núcleo (MSR IA32_THERM_STATUS) y la potencia de paquete (RAPL) vía el driver firmado PawnIO. Es la única vía a temp/vatios de CPU en Intel: Intel no ofrece SDK de monitorización. Requiere PawnIO instalado (github.com/namazso/PawnIO)."]
            = "Reads the per-core temperature (MSR IA32_THERM_STATUS) and the package power (RAPL) via the signed PawnIO driver. It is the only route to CPU temperature and watts on Intel: Intel offers no monitoring SDK. Requires PawnIO installed (github.com/namazso/PawnIO).",
        ["Solo muestra el dato. Para leerlo en Intel, instala PawnIO y activa Diagnóstico → «Sensores CPU (PawnIO)». Colorea hacia rojo cerca del Tjmax."]
            = "Only displays the value. To read it on Intel, install PawnIO and turn on Diagnostics → «CPU sensors (PawnIO)». Shades toward red near Tjmax.",
        ["Ventilador vía PawnIO (experimental)"] = "Fan via PawnIO (experimental)",
        ["Lee el % del ventilador desde el controlador embebido (EC) del portátil vía el driver firmado PawnIO, usando un mapa de registros por modelo tomado de NoteBook FanControl. Best-effort: si tu modelo no está en el mapa verás «—», y en un modelo no verificado el valor podría ser impreciso. Requiere PawnIO instalado."]
            = "Reads the fan % from the laptop's embedded controller (EC) via the signed PawnIO driver, using a per-model register map taken from NoteBook FanControl. Best effort: if your model is not in the map you will see «—», and on an unverified model the value may be off. Requires PawnIO installed.",
        ["Colorear barras"] = "Colour bars",
        ["Por proceso"] = "By process",
        ["Por núcleo"] = "By core",
        ["Por proceso = quién usa cada núcleo (barra subdividida). Por núcleo = un color sólido por núcleo (casa con la gráfica y resalta el modo C0/combinada). Auto sigue a la gráfica principal (proceso en «Total», núcleo en las demás)."]
            = "By process = who is using each core (subdivided bar). By core = one solid colour per core (matches the chart and makes the C0/combined mode stand out). Auto follows the main chart (process in «Total», core in the others).",
        ["(el helper no respondió; ¿está corriendo y con PawnIO activado?)"]
            = "(the helper did not answer; is it running with PawnIO enabled?)",
        ["¡Copiado al portapapeles!"] = "Copied to clipboard!",
        ["No se pudo copiar"] = "Could not copy",

        // ── Updates ───────────────────────────────────────────────────────────────────────────
        ["Actualizaciones"] = "Updates",
        ["Buscar actualizaciones automáticamente"] = "Check for updates automatically",
        ["Al arrancar (y a diario) consulta GitHub Releases. Solo se contacta la API pública de GitHub; no se envía nada tuyo."]
            = "On startup (and daily) checks GitHub Releases. Only GitHub's public API is contacted; nothing about you is sent.",
        ["Versión actual: {0}"] = "Current version: {0}",
        ["Buscar ahora"] = "Check now",
        ["Actualizar ahora"] = "Update now",
        ["Actualizar a {0}"] = "Update to {0}",
        ["Hay una versión nueva disponible ({0}). Clic para actualizar."]
            = "A new version is available ({0}). Click to update.",
        ["Buscando…"] = "Checking…",
        ["No se pudo comprobar a las {0} (sin conexión o sin releases)."] = "Couldn't check at {0} (offline or no releases).",
        ["Estás en la última versión (comprobado a las {0})."] = "You're on the latest version (checked at {0}).",
        ["Esta instalación no se actualiza sola: abierta la página de {0} en el navegador."] = "This install doesn't update itself: opened the {0} page in the browser.",
        ["Actualizar a {0}"] = "Update to {0}",
        ["La búsqueda automática está desactivada: pulsa «Buscar ahora» para comprobar."] = "Automatic checking is off: click «Check now» to check.",
        ["Disponible {0} — pulsa «Actualizar»."] = "{0} available — click «Update».",
        ["Instalar automáticamente (silencioso)"] = "Install automatically (silent)",
        ["Al detectar una versión nueva, la descarga e instala sola en segundo plano y reinicia el panel — sin diálogos ni navegador. Windows pedirá permiso una vez: una instalación para todo el equipo no puede hacerse sin ello (sin aviso si tienes el UAC desactivado). Activarlo activa también «Buscar actualizaciones»."]
            = "When a new version is found, it downloads and installs itself in the background and restarts the panel — no dialogs, no browser. Windows will ask for consent once: a machine-wide install cannot happen without it (no prompt at all if you have UAC off). Turning it on turns on «Check for updates» too.",
        ["Instalando {0} automáticamente…"] = "Installing {0} automatically…",
        ["Actualizando a {0}…"] = "Updating to {0}…",
        ["No se pudo actualizar automáticamente."] = "Automatic update failed.",
        ["Descargando {0}…"] = "Downloading {0}…",
        ["Descargando… {0}%"] = "Downloading… {0}%",
        ["Instalando…"] = "Installing…",
        ["No se pudo actualizar. Prueba a descargarlo manualmente."] = "Update failed. Try downloading it manually.",
        ["No se pudo actualizar a {0}: {1}."] = "Couldn't update to {0}: {1}.",
        ["No se pudo actualizar a {0}: {1}. Pulsa «Actualizar» para reintentar."]
            = "Couldn't update to {0}: {1}. Click «Update» to try again.",
        ["Detalles en {0}"] = "Details in {0}",
        ["Ya hay una actualización en curso."] = "An update is already in progress.",
        // Why msiexec gave up, as spliced into the messages above.
        ["se canceló el aviso de Windows (UAC)"] = "the Windows (UAC) prompt was dismissed",
        ["error irrecuperable durante la instalación"] = "fatal error during installation",
        ["ya había otra instalación en curso"] = "another installation was already in progress",
        ["la instalación no terminó en {0} minutos"] = "the install did not finish within {0} minutes",
        ["el paquete descargado no se pudo abrir"] = "the downloaded package couldn't be opened",
        ["ya hay otra versión instalada"] = "another version is already installed",
        ["una instalación silenciosa no puede pedir permisos de administrador"]
            = "a silent install cannot ask for administrator rights",
        ["msiexec devolvió el error {0}"] = "msiexec returned error {0}",
        ["msiexec informó de éxito pero la versión no cambió"] = "msiexec reported success but the version didn't change",
        ["el intento anterior no llegó a informar del resultado"] = "the previous attempt never reported a result",

        // ── First-run dialog ──────────────────────────────────────────────────────────────────
        ["SidebarMonitor — activar sensores de tu Ryzen"] = "SidebarMonitor — enable your Ryzen's sensors",
        ["Para leer temperatura, vatios, residencia C0 y el boost por núcleo de tu Ryzen, SidebarMonitor usa el AMD Ryzen Master Monitoring SDK: el driver oficial de AMD, firmado y compatible con Integridad de Memoria (HVCI). No usa WinRing0 ni drivers dudosos."]
            = "To read your Ryzen's temperature, watts, C0 residency and per-core boost, SidebarMonitor uses the AMD Ryzen Master Monitoring SDK: AMD's official driver, signed and compatible with Memory Integrity (HVCI). It does not use WinRing0 or any dubious drivers.",
        ["AMD exige que aceptes la licencia (EULA) de su SDK antes de utilizarlo. Es un software «de evaluación», se ofrece sin garantía y con responsabilidad limitada por parte de AMD."]
            = "AMD requires you to accept its SDK license (EULA) before using it. It is \"evaluation\" software, provided without warranty and with limited liability on AMD's part.",
        ["Si no la aceptas, la app funciona igual pero en modo básico: uso y frecuencia por núcleo vía Windows (PDH), más red, discos y GPU. Podrás cambiar de opinión más adelante."]
            = "If you don't accept it, the app still works but in basic mode: per-core usage and frequency via Windows (PDH), plus network, disks and GPU. You can change your mind later.",
        ["Ver la licencia completa de AMD (License.rtf) »"] = "View AMD's full license (License.rtf) »",
        ["He leído y acepto la licencia del SDK de monitorización de AMD."]
            = "I have read and accept the AMD monitoring SDK license.",
        ["Aceptar y activar sensores"] = "Accept and enable sensors",
        ["Seguir sin el SDK (modo básico)"] = "Continue without the SDK (basic mode)",
        ["SidebarMonitor — nota sobre CPUs Intel"] = "SidebarMonitor — note about Intel CPUs",
        ["Tu CPU es Intel. A diferencia de AMD (que publica un SDK oficial firmado), Intel no ofrece una vía oficial y firmada para leer la temperatura y los vatios del procesador."]
            = "Your CPU is Intel. Unlike AMD (which publishes an official signed SDK), Intel does not offer an official, signed way to read the processor's temperature and watts.",
        ["Esos sensores viven en registros del chip (MSR) a los que solo se llega con un driver a nivel de kernel (ring 0). SidebarMonitor los lee con PawnIO, un driver firmado que instalas tú aparte, si quieres."]
            = "Those sensors live in the chip's registers (MSR), reachable only with a kernel-level (ring 0) driver. SidebarMonitor reads them through PawnIO, a signed driver you install separately, if you want it.",
        ["Lo que verás sin instalar nada: uso y frecuencia por núcleo (Windows PDH), procesos, red, discos y su temperatura, y la GPU — incluida temperatura/vatios si el driver de tu GPU (NVIDIA / AMD / Intel) los expone."]
            = "What you will see without installing anything: per-core usage and frequency (Windows PDH), processes, network, disks and their temperature, and the GPU — including temperature/watts if your GPU driver (NVIDIA / AMD / Intel) exposes them.",
        ["Para tener temperatura y vatios: instala PawnIO (pawnio.eu) y activa Ajustes → Diagnóstico → «Sensores CPU (PawnIO)». Puedes hacerlo cuando quieras."]
            = "To get temperature and watts: install PawnIO (pawnio.eu) and turn on Settings → Diagnostics → «CPU sensors (PawnIO)». You can do it at any time.",
        ["Entendido, continuar"] = "Got it, continue",
        ["No encuentro License.rtf empaquetada. Está en la instalación del SDK de AMD, normalmente en C:\\Program Files\\AMD\\RyzenMasterMonitoringSDK\\License.rtf."]
            = "I can't find a bundled License.rtf. It's in the AMD SDK installation, usually at C:\\Program Files\\AMD\\RyzenMasterMonitoringSDK\\License.rtf.",
        ["Licencia de AMD"] = "AMD license",

        // ── Battery section ───────────────────────────────────────────────────────────────────
        ["BATERÍA"] = "BATTERY",
        ["quedan {0}"] = "{0} left",
        ["llena en ~{0}"] = "full in ~{0}",
        ["cargando"] = "charging",
        ["con batería"] = "on battery",
        ["conectada · llena"] = "plugged in · full",
        ["conectada"] = "plugged in",

        // ── Alerts (notifications + Settings → Alertas) ───────────────────────────────────────
        ["CPU muy caliente"] = "CPU running hot",
        ["{0:F0} °C, a {1:F0} °C de su límite térmico"] = "{0:F0} °C, {1:F0} °C below its thermal limit",
        ["GPU muy caliente"] = "GPU running hot",
        ["Memoria casi llena"] = "Memory almost full",
        ["{0:F0} % en uso"] = "{0:F0} % in use",
        ["Batería baja"] = "Battery low",
        ["{0:F0} % · quedan {1}"] = "{0:F0} % · {1} left",
        ["Poco espacio en disco"] = "Low disk space",
        ["{0} alertas"] = "{0} alerts",
        ["{0} — quedan {1} ({2:F0} % libre)"] = "{0} — {1} left ({2:F0} % free)",
        ["Alertas"] = "Alerts",
        ["Un aviso en la bandeja cuando una lectura se queda pasado su umbral, aunque el panel esté plegado, minimizado u oculto. Cada alerta avisa una vez y no vuelve a hacerlo hasta que el valor regresa claramente a la normalidad, y nunca antes de 10 minutos."]
            = "A tray notification when a reading stays past its threshold, even with the panel folded, minimised or hidden. Each alert fires once and not again until the value is clearly back to normal, and never within 10 minutes.",
        ["En la zona roja del panel: a 4 °C de su límite térmico (Tjmax), o 90 °C si no se conoce. Durante 10 s seguidos."]
            = "In the panel's red zone: within 4 °C of its thermal limit (Tjmax), or 90 °C if unknown. For 10 s straight.",
        ["La GPU más caliente, durante 10 s seguidos."] = "The hottest GPU, for 10 s straight.",
        ["Umbral de GPU"] = "GPU threshold",
        ["Durante 30 s seguidos."] = "For 30 s straight.",
        ["Umbral de memoria"] = "Memory threshold",
        ["Cualquier unidad fija. Se comprueba una vez por minuto."] = "Any fixed drive. Checked once a minute.",
        ["Avisar con menos de"] = "Warn below",
        ["5 % libre"] = "5 % free",
        ["10 % libre"] = "10 % free",
        ["15 % libre"] = "15 % free",
        ["20 % libre"] = "20 % free",
        ["Solo mientras se descarga. En un sobremesa no hace nada."] = "Only while discharging. Does nothing on a desktop.",
        ["Umbral de batería"] = "Battery threshold",
        ["Probar aviso"] = "Test notification",
        ["Muestra un aviso de ejemplo, para ver dónde y cómo aparecen."] = "Shows a sample notification, to see where and how they appear.",
        ["Alerta de prueba"] = "Test alert",
        ["Así se verán los avisos de SidebarMonitor."] = "This is how SidebarMonitor's alerts will look.",
    };
}
