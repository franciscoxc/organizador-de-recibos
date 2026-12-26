# Organizador de Recibos

**[Descargar para Windows x64](https://github.com/franciscoxc/organizador-de-recibos/releases/download/v1.2.12/Organizador.de.Recibos.x64.exe)** · [Windows ARM64](https://github.com/franciscoxc/organizador-de-recibos/releases/download/v1.2.12/Organizador.de.Recibos.arm.exe)

Organizador de Recibos es una app para Windows que toma los PDF con los recibos
de sueldo de todos los empleados juntos y los separa: un PDF por empleado y por
mes. Con la nómina de AFIP, revisa además que no falte el recibo de nadie, y en
la pestaña Clientes revisa de una vez los recibos firmados de todos los clientes
del estudio. En la pestaña Descargas acomoda en su lugar los recibos firmados y
los papeles de ARCA que se bajan, de cualquier cliente y como vengan, y avisa
cuando sube la ART. Y arma la planilla de la ART para el certificado de cobertura
de los clientes de InfoControl.

## Qué deja

- Un PDF por empleado y mes, con el nombre `APELLIDO NOMBRE MM AAAA.pdf`
  (por ejemplo `PEREZ JUAN 07 2026.pdf`). Si dos empleados se llaman igual,
  cada archivo lleva además el CUIL.
- Si está marcada la casilla «Estampar las iniciales en la firma», las iniciales
  del empleado sobre «FIRMA DEL EMPLEADO» (por ejemplo `P.J.`), en negro y con
  Segoe Print, la letra manuscrita que trae Windows. Si un recibo ocupa dos hojas,
  quedan juntas en el mismo PDF y las dos llevan las iniciales. La casilla
  recuerda cómo la dejaste.
- Uno con todos juntos, `EMPLEADOR RECIBOS FIRMADOS MM AAAA.pdf` (sin
  «FIRMADOS» si no llevan iniciales), en el orden en que vinieron. Si ya existe y
  tiene a todos, no se toca; si le falta alguien, se le suma al final, sin
  cambiar lo que tenía.
- Todo dentro de una carpeta con el nombre del empleador, al lado de los PDF
  originales.
- Nunca reemplaza un recibo: si ya estaba separado, lo deja como está y lo
  avisa. Para rehacerlo, borra antes el viejo. El combinado es lo único que se
  reescribe, y solo para sumarle al final lo que le faltaba.
- Si los PDF están fuera de la PC (una unidad de red como `Z:`), antes de
  guardar pregunta: dice cuántos recibos son, si va también el combinado y en qué
  carpeta van.

## Cómo se usa

1. Abre `Organizador de Recibos`.
2. Tira uno o varios PDF (o una carpeta) a la tarjeta, o haz clic en ella para
   buscarlos.
3. Cada recibo separado vuela a la ficha de la carpeta del empleador; al tocar la
   ficha se abre la carpeta.

La ventana tiene el diseño de Windows 11: sigue el modo claro u oscuro de Windows
y usa su fondo Mica.

También puedes arrastrar los PDF sobre el ícono del `.exe` o usar
`Enviar a → Organizador de Recibos` en el menú del botón derecho del Explorador.

Reconoce dos formatos de recibo: la hoja apaisada con original y duplicado lado a
lado, y la hoja vertical con una sola copia.

Lee el texto del PDF directamente. Si la hoja es un escaneo, usa el OCR que trae
Windows, sin instalar nada.

## Revisar la nómina

Si en la tarjeta también tiras la nómina de la declaración jurada de AFIP
(F.931, la página «Ver Nómina» guardada como PDF), la app la lee con el OCR y
revisa que cada empleado tenga su recibo de ese mes. La ventana se estira y
muestra un ✓ o una ✗ por empleado, primero los que faltan, y en la barra de
estado de abajo «Todos OK» o cuántos recibos faltan.

- Si los recibos están en la carpeta del mes de un cliente, no hace falta tirar
  la nómina: la busca ahí, como la pestaña Clientes (en esa carpeta y en las que
  tiene adentro, menos la de los firmados).
- Cruza por CUIL, no por nombre: la nómina y los recibos escriben los nombres
  distinto, y el dígito verificador descarta los números mal leídos.
- Con la nómina, también encuentra al que la hoja de un escaneo no nombra bien:
  por el CUIL como lo haya leído el OCR, por el nombre o por un CUIL casi igual.
  Su recibo se guarda con el nombre como lo escribe su recibo sin firmar. El
  encontrado solo por el nombre lleva una marca adentro y en la revisión dice
  «encontrado por el nombre: ilegible, revisar», como en la pestaña Clientes.
- Al tocar a alguien que tiene su recibo, se abre ahí mismo con su hoja, como en
  la pestaña Clientes; tocar la hoja la abre entera.
- Busca los recibos en la carpeta de la nómina, en las carpetas que tiene
  adentro (ahí está la del empleador) y en las carpetas donde exportó hace poco,
  aunque la app se haya cerrado en el medio.
- Da igual el orden: la nómina se puede tirar antes, después o junto con los
  recibos. Si llega primero, al separar después los recibos de ese mes vuelve a
  revisar sola.
- Un PDF con los recibos de todos juntos no cuenta: no prueba que el de cada uno
  se haya separado. Todo se procesa en tu computadora: los recibos no
salen de ella.

## Revisar todos los clientes

En la pestaña **Clientes**, la app recorre las carpetas de los clientes del
estudio y, para el mes elegido, revisa que cada empleado de la nómina de AFIP
tenga su recibo firmado en «RECIBOS FIRMADOS <MES>».

- El mes se elige con las flechas. Para cada cliente, la app busca sola la
  carpeta de ese mes, la nómina (aunque venga partida en varios PDF) y la carpeta
  de los firmados. La del mes puede nombrar el año («SUELDOS OCTUBRE 2026», «10
  2026») o no («10 OCTUBRE», «PEREZ SUELDOS NOVIEMBRE»): entonces el año es el de
  la carpeta de arriba, «LIQUIDACIONES DE SUELDOS 2026» o una del año adentro de
  ella.
- Lee los firmados que llegan como foto o escaneados con un OCR que viene
  adentro de la app, sin instalar nada. Primero hace una lectura rápida de todo,
  así ya se puede empezar a trabajar; después vuelve sobre las hojas en las que
  no encontró a nadie: las gira si vinieron de costado, las agranda y les sube el
  contraste. Para reconocer al empleado le alcanzan los primeros diez dígitos del
  CUIL, porque la cajita del recibo suele tapar el último. Si el CUIL no se lee,
  lo busca por el nombre, en el texto o en el nombre del archivo. Las palabras
  del nombre del empleador, que encabeza todos los recibos, y las de quien ya
  está en la hoja por su CUIL no alcanzan para decir que hay alguien más. Si se lee con
  uno o dos dígitos cambiados, como pasa en las fotos movidas, alcanza con que
  también esté el nombre. Los que encuentra así quedan marcados «ilegible,
  revisar», y en la lista de clientes dice cuántos hay. Una hoja escaneada puede
  traer dos recibos: cada empleado se busca por su cuenta. Y si el escaneo ya
  trae el texto que le puso el escáner, que suele leer peor, la app lo vuelve a
  leer con su OCR cuando ese texto no alcanza para encontrar a todos.
- Primero revisa a todos los clientes sin el OCR, que es un instante: los que ya
  están leídos, o no tienen fotos ni escaneos nuevos, aparecen enseguida. Los que
  tienen hojas para leer dicen cuántas («12 hojas por leer») y esperan su turno:
  el OCR va de a un cliente, y uno con muchas fotos ya no frena a los que siguen.
- La misma imagen se lee una sola vez. Si una foto se bajó dos veces, o las mismas
  hojas están repetidas en varios PDF, la app las reconoce por la huella de la
  imagen y no las vuelve a leer, ni siquiera a fondo. Tampoco las repite en el PDF
  que guarda de cada empleado.
- La lectura a fondo no repite una pasada que daría lo mismo. Con la app abierta,
  lo que ya leyó de una hoja no lo lee otra vez: ni la primera pasada, que era
  igual a la lectura rápida, ni la ampliada de una foto chica, a la que no hay
  nada que ampliarle. El resultado es el mismo y la tanda tarda menos.
- La lectura rápida empieza por una pasada liviana, con la versión más chica de
  los mismos modelos, que lee la hoja en un tercio del tiempo. Si con eso ya se ve
  el recibo del mes de alguien de la nómina, alcanza. Si no, la hoja se lee como
  siempre: la que está de costado, la constancia, el recibo de otro mes o sin el
  mes a la vista, y la que trae el CUIL de alguien que no es de la nómina, que
  puede ser un segundo recibo mal leído. En Descargas, donde todavía no se sabe de
  qué cliente es la hoja, alcanza con que traiga un CUIL y diga de qué mes es.
- En el mes del aguinaldo, quien tiene los dos recibos lleva dos renglones, el del
  sueldo y el del aguinaldo, cada uno con su firma, sus iniciales y su PDF. La app
  distingue la foto de cada uno por lo que dice («SAC», «segundo semestre») y, si
  eso no se lee, por los importes de los recibos sin firmar.
- Un papel que nombra a un empleado y no es su recibo firmado no cuenta: una
  nómina, un DNI, un certificado médico, una hoja con tres empleados o más, o el
  recibo sin firmar que separó la app. El panel dice cuál es.
- Lo que no se pudo leer no pasa por bueno: el cliente queda en amarillo, con «1
  cosa para mirar», y el panel dice qué pasó. Puede ser una nómina dañada o con un
  CUIL que no se lee, una carpeta sin permiso, o un recibo de dos hojas del que
  volvió una sola. Un archivo que no se puede abrir no frena a los demás clientes.
- Si entre los firmados hay un recibo de otro mes (dice «período de pago 09/2026»
  y la carpeta es la de octubre), no cuenta como firmado de nadie. El renglón del
  cliente lo avisa («6 recibos de septiembre mal ubicados»), también cuando su mes
  ya los tiene: pasa cuando el cliente manda otra vez los del mes anterior. Arriba
  del panel aparecen en un recuadro naranja, «Recibos mal ubicados en la carpeta»,
  que dice a qué mes corresponden. Cada archivo va con quiénes están, su vista
  previa y su casilla: «Llevar a septiembre» si su mes todavía no lo tiene, o
  «Quitar» si ya lo tiene. De quién es cada uno lo dice la nómina de su mes, que
  conoce también a los que ya no están. Al guardar, lo que se lleva queda derecho,
  con contraste y con su nombre en los firmados de su mes (y se crea esa carpeta
  si no está), sin pisar nada. El original pasa aparte, a «MAL UBICADOS», en la
  carpeta del mes: no se borra, y la app deja de contarlo. Un archivo que trae
  también hojas de este mes no se mueve. Si el período sale del texto que le puso
  el escáner, antes lo confirma la lectura de la app.
- Un renglón por cliente, siempre por orden alfabético: mientras sigue leyendo, la
  lista no se reordena y se puede ir mirando lo ya revisado. El color de cada
  renglón dice cómo está. Como en el Explorador, escribir el comienzo de un nombre
  salta a ese cliente, la misma letra otra vez pasa al siguiente, y Enter lo abre.
- Abajo, la barra de estado dice cómo está el mes. Su ojo sirve para ocultar
  clientes en ese mes: al abrirlo, cada cliente muestra el suyo; el de ojo cerrado
  no se lee ni se cuenta, y al cerrar el de la barra se va de la lista. Al lado
  dice cuántos hay ocultos, y abriéndolo de nuevo se los vuelve a mostrar. Cada
  mes tiene su lista. Los que no tienen carpeta del mes (casi siempre, clientes
  cuyos sueldos no lleva el estudio) se ocultan solos: con el ojo abierto se ven
  con su raya gris, y el día que aparece la carpeta vuelven a la lista. También
  los que no tienen ningún firmado ni ese mes ni el anterior: el estudio les
  liquida los sueldos pero no les junta las firmas. Apenas mandan uno, vuelven a
  la lista. Para trabajar con uno igual (por ejemplo, para firmarle los recibos
  con las iniciales), su ojo lo muestra en ese mes.
- Al tocar un cliente, a la derecha se abre un panel con sus empleados y los
  archivos en los que no encontró a nadie de la nómina (una baja, un DNI, una foto
  ilegible). Se abre también mientras se lo está leyendo, y dice por dónde va.
  Al lado de «Abrir la carpeta», un portapapeles copia la dirección de esa
  carpeta, para pegarla en otro programa (Infocontrol, al subir los recibos).
- Abajo de todo en el panel, un acordeón «ART» con lo del mes, que cerrado dice
  lo más importante: la aseguradora y la alícuota de la constancia, comparada con
  la del mes anterior, y si el F931 usó esa alícuota. Si declaró otra, dice cuánto
  de más o de menos por mes. También avisa si la constancia dice que no tiene ART
  vigente, y si falta la del mes cuando los meses anteriores la tenían. Con una
  suba, «Copiar el mensaje para el cliente» deja listo un texto que le explica
  por qué el VEP viene más alto.
- En los clientes de InfoControl, el acordeón compara además el certificado de
  cobertura del mes (el PDF con «CERT» y «ART» en el nombre, en la carpeta del mes
  del cliente en InfoControl) con la nómina: nombra a los empleados que no figuran
  y dice si el certificado todavía no está. Lo que hay que mirar se avisa también
  arriba del panel, y un toque lleva hasta el acordeón abierto.
- «Guardar» se puede usar apenas termina la lectura rápida: la lectura a fondo
  de las hojas difíciles puede tardar, y lo que encuentre se guarda después.
- Los que se fueron en el mes también están en la nómina, y su recibo es la
  liquidación final. La app los reconoce por la constancia de baja de ARCA, que
  dice cuándo se fueron, o por el nombre del archivo («LIQ FINAL …»), y lo dice
  así: «baja el 01/10/2026 · falta la liquidación final firmada». Las constancias
  de ARCA (altas y bajas) nunca cuentan como el recibo de nadie.
- Si la liquidación final firmada ya está guardada con las bajas firmadas del mes
  («BAJAS FIRMADAS\LIQ FINAL 01 11 2026 PEREZ.pdf»), cuenta como firmada: la app la
  reconoce por el nombre del archivo, con cualquier palabra del nombre de quien se
  fue, y la deja donde está, sin sumarla al PDF de los firmados.
- Las altas, bajas y modificaciones firmadas que el cliente manda con los recibos,
  en foto o escaneadas, «Guardar» las deja aparte, derechas y con contraste, con el
  nombre que les pone el estudio («BAJA PEREZ JUAN 23 10 2026.pdf»), en la carpeta
  de las altas y bajas del mes de su fecha: la que ya tenga ese mes («ALTAS Y BAJAS
  FIRMADAS», «BAJAS FIRMADAS OCTUBRE»; un alta no va a la de las bajas) o, si no hay
  ninguna, una «ALTAS Y BAJAS FIRMADAS» nueva. De quién es lo dice el CUIL; si no se
  lee, el nombre, y entonces queda para revisar. Si el estudio ya la guardó a mano en
  esa carpeta, la misma foto u otra de la misma constancia, no la guarda otra vez:
  para saberlo, lee lo que hay ahí (una sola vez). La constancia de ARCA tal cual, con
  su texto, es la sin firmar: esa no se guarda. El original queda donde está.
- Si un cliente no mandó ningún recibo firmado, el panel lo avisa y ofrece
  armarlos todos con las iniciales del estudio sobre los recibos originales. Es
  un último recurso, para cuando ya no hay tiempo de volver a pedirlos: cada uno
  se puede mirar antes de guardar, van al consolidado como los demás, y en la
  lista quedan como «con iniciales».
- Lo leído se recuerda: la segunda revisión lee solo lo nuevo. Y lo que ya pasó
  por la lectura a fondo no se vuelve a intentar, tampoco en una copia del mismo
  archivo con otro nombre.
- Las nóminas leídas también quedan guardadas en esa PC, para las tres pestañas.
  Si el estudio cambia una (otra fecha de modificación u otro tamaño) o agrega
  otra, se lee de nuevo.
- La primera vez, la app usa la carpeta de trabajo del estudio, si esa PC la tiene.
  En otra se elige una sola vez y queda guardada.
  Puede ser la de un grupo («A PERSONAS FISICAS 2026») o la de más arriba del
  estudio: la app baja sola por las carpetas que nombran el año del mes elegido y
  junta a todos, personas físicas y jurídicas. Si la ruta elegida nombra el año,
  al pasar a otro año la app busca la del año nuevo. Para elegir otra, la
  carpetita de la barra del mes; al pasar por encima dice cuál se está usando.

Nada se escribe en las carpetas de los clientes sin permiso. «Guardar» abre en el
panel de la derecha la lista exacta de lo que va a guardar y espera un segundo
clic:

- Un PDF por empleado con su recibo firmado derecho, con más contraste y con el
  nombre de siempre, en la carpeta de los firmados. Cuando el nombre cambia (la
  foto se llamaba `IMG_2034.jpg`), un lápiz al lado del empleado lo avisa. La
  foto original queda como estaba, con su nombre. Los que encontró solo por el
  nombre («ilegible, revisar») también se guardan, con una marca adentro: en la
  revisión siguiente siguen para revisar, no cuentan como firmados. El del
  aguinaldo lleva «SAC» en el nombre («PEREZ JUAN SAC 12 2026.pdf») y, si dos
  empleados se llaman igual, cada archivo lleva su CUIL.
- Las hojas de un PDF escaneado con varios recibos (Adobe Scan, un escáner) se
  separan igual que las fotos, aunque el PDF traiga su propio texto.
- Las iniciales del estudio, solo en los recibos que elijas, entre los que no
  volvieron firmados: una copia del recibo sin firmar con las iniciales, en la
  carpeta de los firmados. En la lista quedan como «con iniciales», no como
  firmados.
- El consolidado, `CLIENTE RECIBOS FIRMADOS MM AAAA.pdf`: todos los recibos que
  firmaron los empleados, en un PDF, derechos y con contraste (un PDF hecho en la
  computadora va tal cual). Las copias con iniciales también van, marcadas por
  dentro: la revisión siguiente las sigue contando «con iniciales», y si después
  llega el firmado, se suma al final. Una hoja con dos
  recibos va una sola vez, un recibo de dos hojas va entero, y un escaneo, con sus
  hojas en el orden en que vino. Primero van los sueldos y después los aguinaldos.
  Si ya existe y tiene a todos, no se toca. Si le falta alguien (una foto que
  llegó después), se completa: sus hojas quedan como estaban y lo que faltaba va
  al final. Cada hoja lleva escrito, invisible, quién está en ella: la revisión
  siguiente lo lee sin OCR, y con Ctrl+F se busca a cualquiera.
- `FALTAN RECIBOS FIRMADOS MM AAAA.txt`, con los que faltan, los archivos en los
  que no encontró a nadie y los recibos de otro mes que estaban entre los
  firmados.
- La carpeta «RECIBOS FIRMADOS <MES>», solo si hay algo para guardar adentro.
- Los recibos de otro mes que se tildaron en el recuadro naranja: cada uno
  derecho, con contraste y con su nombre en los firmados de su mes, con el CUIL y
  el período en las palabras clave, así la revisión de ese mes los cuenta. El
  archivo mal ubicado pasa a «MAL UBICADOS», en la carpeta del mes, recién cuando
  lo suyo está en su mes; si ya hay uno con ese nombre, va con otro.

Todo va a la carpeta de los firmados, que es lo que manda el cliente (la de su
mes, para los recibos de otro mes). Los originales quedan donde estaban, salvo los
mal ubicados que se tildaron, que pasan aparte sin borrarse. Los recibos
sin firmar, los que arma el estudio para mandarle, no se tocan ni se separan: la
app solo los lee. Nunca borra un archivo, y el único que reemplaza es el
consolidado, al completarlo: lo arma aparte y recién entero ocupa el lugar del
anterior, así que si algo falla queda el que había. Fuera de eso, si ya existe un
archivo con ese nombre, lo deja como está. Mientras guarda, la ventana no se cierra: espera a
terminar, para no dejar un archivo a medio escribir.

## La planilla de la ART

Para el certificado de cobertura de los clientes de InfoControl, el estudio manda
cada mes una planilla con los empleados de cada uno. En la pestaña Clientes,
**Planilla ART** la arma con las nóminas de ARCA del mes:

- Busca la carpeta de InfoControl al lado de la de los clientes (la que dice
  «INFO CONTROL», y adentro la de los activos) y cruza cada cliente de ahí con su
  carpeta de sueldos por el nombre. Si un nombre no coincide, lo dice, para
  igualar las dos carpetas.
- Una hoja por cliente y un resumen adelante: cada empleado con su CUIL y «SI»
  en la columna del mes, también los que entraron o se fueron en el mes. Las
  altas y bajas del mes se cuentan en el resumen y se ven en el panel.
- Quedan afuera los que están en la nómina solo por la liquidación final (se
  fueron el 1 del mes o antes) y los regularizados con el PER (modalidades 704 a
  706).
- Antes de guardar se ve todo en el panel. Se guarda como un Excel nuevo, donde
  se elija, y se abre. No cambia nada en las carpetas de los clientes.

## Acomodar las descargas

En la pestaña **Descargas**, la app mira una carpeta de esta PC donde se bajan,
como vengan, los recibos firmados de cualquier cliente (las fotos de WhatsApp,
los PDF). Es la «Descargas» de Windows, hasta que se elige otra con la carpetita
de arriba. La flecha en círculo la vuelve a mirar.

- Lee cada archivo y encuentra de qué cliente, mes y empleado es cada recibo: el
  mes, por el período del recibo; el año, el último en que pasó ese mes antes de
  la fecha del archivo (un recibo de septiembre bajado el año pasado no va a
  septiembre de este año); el cliente y el empleado, por el CUIL en las nóminas
  de ese mes de todos los clientes. Solo por el CUIL: entre todos los clientes, un
  mismo apellido puede estar en más de una nómina.
- Aparecen solo los clientes con recibos encontrados. Al tocar uno, el panel
  muestra sus recibos por mes, cada uno con el nombre con que se guardará y su
  vista previa, derecha y con contraste.
- Las altas, bajas y modificaciones firmadas van aparte, como en Clientes: a la
  carpeta de las altas y bajas del mes de su fecha, con el nombre que les pone el
  estudio. El panel cuenta cada cosa por lo que es («2 recibos y 1 baja»).
- Los papeles de ARCA y de la ART que se bajan cada mes también van a su lugar:
  el F931 y su acuse, la nómina, el VEP, la DDJJ y la boleta de la obra social, y
  la constancia de alícuotas de la ART. La app los reconoce por su texto,
  encuentra al cliente por el CUIT en las nóminas y los guarda tal cual vinieron
  donde ese cliente guardó el mismo papel en los meses anteriores, con el mismo
  nombre llevado al período nuevo («PEREZ SUSS F931 10 2026.pdf» de octubre pasa
  a «PEREZ SUSS F931 11 2026.pdf»). Si nunca guardó uno así, queda en «REVISAR»:
  no se sabe dónde lo guarda el estudio. Si el nombre ya es de otro papel (una
  rectificativa), el nuevo va con «(2)»: nada se pisa. Las boletas del sindicato
  (SEC, FAECYS, INACAP) y los papeles guardados como imagen, sin texto, todavía
  no: quedan en «REVISAR».
- La constancia de la ART se compara con la del mes anterior. Si subió la
  alícuota, el aviso dice cuánto más cuesta por mes con los sueldos del F931
  («unos $ 30.080 más por mes»), y «Copiar el mensaje para el cliente» deja listo
  un texto que le explica por qué el VEP viene más alto. También avisa si dice
  que no tiene ART vigente, si cambió de ART o si se pidió con otro CUIT: con el
  CUIL de un empleado, por ejemplo, la constancia dice que no tiene ART.
- Lo que no se sabe de quién es (no se lee el CUIL, no dice el mes, es una
  constancia de ARCA sin firmar o una firmada sin fecha legible, un listado con
  varios empleados) aparece en
  «REVISAR», con su vista previa y el motivo, y queda en la carpeta como está. De un archivo de varias hojas sin ningún recibo
  (un extracto, una factura) dice solo eso: «ningún recibo identificado en 170
  hojas».
- Una hoja que se leyó bien y no trae ninguna palabra de un recibo de sueldo
  (empleado, obra social, CUIL…) no pasa por la lectura a fondo, que es la
  lenta: con una carpeta llena de otros papeles, eso ahorra horas.
- Con «Guardar», cada recibo queda en los firmados de su cliente y su mes (si
  esa carpeta no está, se crea), con el CUIL y el período adentro, así la pestaña
  Clientes lo cuenta. Los originales pasan a «Acomodados», una carpeta adentro de
  la de descargas: nada se borra. Un archivo con alguna hoja sin ubicar queda
  donde está.
- Si un recibo ya está en su carpeta, porque la app ya guardó esas mismas hojas
  con su nombre o porque el mismo archivo ya estaba ahí con otro nombre, no se
  guarda otra vez: su original pasa directo a «Acomodados».
- Si ya hay un recibo guardado con ese nombre y la hoja bajada no está en él (la
  segunda hoja de una liquidación, que llegó otro día), la hoja va a «REVISAR»
  y queda en la carpeta: el recibo guardado no se pisa, y hay que sumarla a
  mano.
- La misma foto bajada varias veces se lee una sola vez, y la carpeta se puede
  revisar seguido: lo leído se recuerda.

## Descargar

Las dos versiones están en la página de releases. Si no sabes cuál usar, prueba
primero la x64. Los SHA-256 de cada versión están en las notas de su release.

Como el `.exe` no está firmado, Windows puede mostrar "Windows protegió tu PC":
toca `Más información` y luego `Ejecutar de todas formas`.

## Actualizaciones

Al abrirse, la app busca en silencio si hay una versión nueva; la flecha
circular de la esquina busca a mano. Si hay una, la descarga, verifica su
huella SHA-256 contra la que publica GitHub y el botón pasa a
`Reiniciar para actualizar`. Si el programa está en una carpeta que no deja
escribir (como Archivos de programa), abre la página de descarga.

## Compilar

Con .NET 10 en Windows: `app/build-windows.bat`. Las pruebas: `dotnet test tests`.

## Componentes de terceros

- [PdfPig](https://github.com/UglyToad/PdfPig), licencia Apache 2.0.
- [PDFium](https://pdfium.googlesource.com/pdfium/), compilado por
  [pdfium-binaries](https://github.com/bblanchon/pdfium-binaries): dibuja las
  hojas que lee el OCR. Sus licencias (BSD, FreeType, libjpeg, ICU y las demás)
  están en `app/PDFium-licencias.txt`.
- [RapidOcrNet](https://github.com/BobLd/RapidOcrNet), licencia Apache 2.0, con
  los modelos PP-OCRv6 de [PaddleOCR](https://github.com/PaddlePaddle/PaddleOCR),
  licencia Apache 2.0: el OCR de las fotos y los escaneos. Corre sobre
  [ONNX Runtime](https://github.com/microsoft/onnxruntime) y
  [SkiaSharp](https://github.com/mono/SkiaSharp), las dos con licencia MIT.
- La fuente Caveat, licencia SIL Open Font License (el texto está en
  `app/Caveat-OFL.txt`). Se usa solo si la PC no tiene Segoe Print, que viene
  con Windows y la app toma de la PC sin incluirla.

## Soporte

[franxc.com/organizador-recibos](https://franxc.com/organizador-recibos/) o
info@franxc.com.
