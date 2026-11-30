<p align="center">
  <img src="docs/logo.png" width="140" alt="Loadgauge">
</p>

<h1 align="center">Loadgauge</h1>

<p align="center">
  Mide cuánta carga aguanta <b>tu propia</b> web: RPS, latencia (p90/p99) y punto de rotura.<br>
  Un solo <code>.exe</code> portable para Windows, con ventana y modo terminal.
</p>

![Captura de Loadgauge](docs/captura.png)

Aplicación portable para Windows 10/11 que mide el rendimiento de **tu propia** web bajo carga: lanza muchos usuarios virtuales a la vez y te dice cuántas peticiones por segundo aguanta, la latencia (incluidos percentiles p90/p99) y dónde empieza a fallar.

Funciona de **dos formas con el mismo `.exe`**: una **ventana (GUI)** con gráfica en vivo, y un **modo terminal (consola)** para scripts y pruebas automáticas. No necesita instalación ni permisos de administrador: usa el .NET Framework 4.8 que ya trae Windows. Puedes copiar el `.exe` a un USB.

![Captura de la herramienta](docs/captura.png)

> ⚠️ **Úsalo solo contra servidores tuyos o con permiso por escrito del dueño.** Saturar un sitio ajeno sin autorización es un delito de daños informáticos (art. 264 del Código Penal). La herramienta te pide confirmación antes de atacar cualquier dirección que no sea de tu red local.

---

## Guía de cada campo

Esta es la parte importante: qué significa y para qué sirve cada casilla de la configuración.

| Campo | Para qué sirve |
|-------|----------------|
| **URL** | La dirección exacta que se va a probar (debe empezar por `http://` o `https://`). Es el endpoint concreto, no solo el dominio: puedes apuntar a `/`, a `/api/login`, a una búsqueda con parámetros, etc. La carga cae **sobre esa ruta**. |
| **Método** | El verbo HTTP de cada petición: `GET` (leer, lo normal), `POST`/`PUT`/`PATCH` (enviar datos, usan el **Cuerpo**), `DELETE`, o `HEAD` (pide solo las cabeceras, sin descargar el contenido). Elige el mismo método que usa de verdad la operación que quieres medir. |
| **Usuarios** | Número de **usuarios virtuales simultáneos**: cuántas peticiones hay "en vuelo" a la vez. Es la palanca principal de la carga. Cada usuario manda una petición, espera la respuesta y manda la siguiente (modelo cerrado, sin solaparse consigo mismo). Más usuarios = más presión sobre el servidor. |
| **Duración (s)** | Cuántos segundos dura la prueba. Al llegar a ese tiempo, para sola. Pon **0** para que corra hasta que pulses **Detener** (o `Ctrl+C` en terminal). |
| **Rampa (s)** | Segundos que tarda en **arrancar todos los usuarios poco a poco** en lugar de soltarlos de golpe. Con rampa 10 y 50 usuarios, entra un usuario nuevo cada 0,2 s. Sirve para ver cómo sube la latencia a medida que entra carga y para no dar un "martillazo" instantáneo que falsee el arranque. 0 = todos a la vez. |
| **Timeout (s)** | Tiempo máximo que se espera por cada respuesta. Si el servidor no contesta en ese plazo, esa petición cuenta como **error de red (tiempo agotado)**. Bájalo para detectar antes cuándo el servidor se atasca; súbelo si tu operación es legítimamente lenta. |
| **Descomprimir (gzip)** | Si está marcado, el cliente acepta y descomprime respuestas `gzip`/`deflate`, como hace un navegador real. Déjalo marcado para medir en condiciones realistas. |
| **Seguir redirecciones** | Si está marcado, cuando el servidor responde 301/302 el cliente sigue la nueva dirección (y mide el total). Si lo dejas sin marcar, la redirección se cuenta tal cual (útil para medir justo ese salto). |
| **Ignorar errores de certificado** | Acepta certificados HTTPS no válidos o autofirmados. **Úsalo solo contra tu propio servidor de pruebas**; nunca para enmascarar un problema real de certificado en producción. |
| **Cabeceras** | Cabeceras HTTP personalizadas, **una por línea**, en formato `Nombre: valor`. El caso típico es autenticarte: `Authorization: Bearer eyJ...`. También `Accept`, `Cookie`, cabeceras propias de tu API, etc. |
| **Cuerpo (POST/PUT)** | El contenido que se envía en el método `POST`/`PUT`/`PATCH` (por ejemplo un JSON de login). Se ignora en `GET`/`HEAD`. |
| **Content-Type** | El tipo del cuerpo que envías: `application/json`, `application/x-www-form-urlencoded`, etc. Solo aplica si hay **Cuerpo**. |
| **Proxies propios** | Proxies **que tú controlas o tienes autorización para usar**, uno por línea. Las peticiones se reparten entre ellos por turnos (round-robin). Sirve para probar tu web **a través de tu propia infraestructura** (balanceador, WAF, proxy de salida), medir la latencia que añade esa capa o comprobar que tu rate-limiter actúa. Déjalo vacío para conexión directa. Formatos aceptados: `host:puerto`, `http://host:puerto` y `http://usuario:clave@host:puerto`. **No descarga ni rota proxies públicos anónimos**: solo usa los que escribas aquí. |

### Qué significan los resultados

- **Peticiones**: total lanzado durante la prueba.
- **Correctas (2xx/3xx)** vs **Errores HTTP (4xx/5xx)** vs **Errores de red** (conexión rechazada, tiempo agotado…). Los errores de red suelen aparecer cuando el servidor se satura: ahí está su **punto de rotura**.
- **RPS** (peticiones por segundo): el caudal que aguanta tu servidor. Se muestra el **actual** (del último medio segundo) y la **media** de toda la prueba.
- **Latencia** y percentiles: **p90 = 18 ms** quiere decir que el 90 % de las peticiones tardaron 18 ms o menos. Los percentiles (p50/p90/p95/p99) importan más que la media, porque la media esconde los picos.
- **Gráfica**: barras = RPS en el tiempo; línea = latencia p90 en el tiempo.

> Consejo: sube los **Usuarios** poco a poco entre pruebas para encontrar a partir de cuántos se dispara la latencia o empiezan los errores. Lo interesante es **la curva**, no un número suelto.

---

## Uso en ventana (GUI)

1. Abre `Loadgauge.exe` (doble clic).
2. Rellena **URL**, **Usuarios**, **Duración**, **Rampa** y lo que necesites de la guía de arriba.
3. Pulsa **Iniciar prueba**. Verás en vivo las métricas, la gráfica de RPS/latencia y el desglose por código de respuesta.
4. **Exportar informe…** guarda un resumen en texto, o la evolución por segundo en CSV (para Excel).

---

## Uso en terminal (consola / scripts)

El **mismo ejecutable** funciona por línea de comandos. Útil para integrarlo en scripts, CI o pruebas programadas:

```
Loadgauge.exe --url https://tu-sitio/ --usuarios 50 --duracion 30 --rampa 5
       [--metodo GET] [--timeout 20] [--cuerpo "..."] [--content-type application/json]
       [--cabecera "Authorization: Bearer xxx"] [--proxy http://host:puerto]
       [--sin-cert] [--redireccion] [--csv salida.csv] [--informe salida.txt]
```

- Muestra el progreso en la propia consola y, al terminar, el resumen (RPS, latencia, códigos).
- `--proxy` se puede **repetir** para dar varios proxies; se reparten por turnos.
- Con `--gui` delante abre la ventana ya rellenada y arrancando (útil para pruebas programadas con gráfica):

```
Loadgauge.exe --gui --url https://tu-sitio/ --usuarios 100 --duracion 60
```

- Para la ayuda rápida: `Loadgauge.exe --ayuda`.

---

## Escalones de carga (buscar el punto de rotura)

En vez de fijar un número de usuarios, Loadgauge puede **subir la carga por niveles** y encontrar solo dónde se rompe tu servidor. Cada nivel dura unos segundos; al terminar se mide su RPS, latencia y porcentaje de errores, y la prueba **para automáticamente** cuando se cruza el umbral de rotura (errores o latencia).

En la **ventana**: marca **«Escalones de carga»**, escribe los niveles de usuarios (`10, 25, 50, 100, 200` o un rango como `10-200/5`), los segundos por nivel y el porcentaje de errores que marca la rotura. La gráfica muestra la escalera de RPS con una línea divisoria por nivel, y el registro resume cada nivel y el punto de rotura.

En **terminal**:

```
Loadgauge.exe --url https://tu-sitio/ --escalones "10,25,50,100,200" --escalon-seg 15
     [--rotura-errores 2] [--rotura-p90 800] [--sin-parar] [--csv niveles.csv] [--informe niveles.txt]
```

- `--escalones` admite listas (`10,25,50`) y rangos (`10-200/5` = 5 niveles repartidos de 10 a 200).
- `--rotura-errores P` marca la rotura si los errores superan el **P %** del nivel; `--rotura-p90 MS` si la latencia p90 supera **MS** ms.
- `--sin-parar` recorre todos los niveles aunque ya se haya roto.
- **Código de salida 2** cuando se detecta rotura (útil en scripts/CI).

Ejemplo de salida:

```
  Usuarios      RPS     p50     p90     p99    Err%   Estado
  --------  -------  ------  ------  ------  ------  ------
         5      302     16ms     17ms     32ms    0.0%  ok
        40    2.508     16ms     18ms     19ms    0.0%  ok
        80      508    160ms    176ms    177ms   57.8%  ROTURA (57.8 % de errores)

Punto de rotura: a partir de 80 usuarios.
Mejor caudal útil: 2.508 RPS con 40 usuarios (p90 18 ms, 0.0 % errores).
```

> Cada nivel abre conexiones nuevas, así que sus primeras peticiones pagan el saludo TCP/TLS: para medidas finas, usa niveles de al menos 10-15 s.

---

## Consejos para que la medida sea fiable

- Ejecuta el probador desde **otro equipo** de la red, no desde el propio servidor: si no, compiten por la CPU y los números engañan.
- Una sola máquina cliente tiene su propio límite; si el cliente se queda sin CPU o sin puertos, verás errores de red que **no** son culpa del servidor.
- Empieza con pocos usuarios y sube: lo interesante es la curva, no un número suelto.

## Compilar

```
powershell -ExecutionPolicy Bypass -File build.ps1
```

Usa el `csc.exe` de .NET Framework que ya trae Windows, sin Visual Studio. Código en `src/`, icono y manifiesto (DPI) en `data/`. El manifiesto hace que la ventana se vea nítida en pantallas con escalado (125 %/150 %) en vez de borrosa.

El logo y el icono se regeneran con `node tools/make-icon.js` (crea `data/app.ico` y `docs/logo.png`, sin dependencias).

Al subir una etiqueta `v*` (por ejemplo `git tag v1.0.0 && git push --tags`), GitHub Actions compila el `.exe` y lo publica en Releases.

## Descargar

Coge `Loadgauge.exe` de la página de [Releases](../../releases) y haz doble clic. No necesita instalación. Al no estar firmado, la primera vez Windows SmartScreen puede avisar: «Más información» → «Ejecutar de todas formas».

## Aviso legal

Loadgauge es para medir el rendimiento de servidores **tuyos o con permiso por escrito del dueño**. Solo usa los proxies que tú indiques y pide confirmación antes de lanzar carga contra cualquier dirección fuera de tu red local. Saturar un servicio ajeno sin autorización es un delito. No lo uses para denegación de servicio.
