# Nivel 2 – Pasarela de Moda (guía de montaje)

## Montaje automático (recomendado)

`Editor/Nivel2Builder.cs` arma todo el nivel por ti. En Unity, menú superior **Nivel 2**:

| Opción | Qué hace |
|---|---|
| **Construir nivel** | Abre `nivel2`, genera escenario, ambientación, 10 coleccionables, obstáculos, pasarela, accesorios del personaje, cámara, UI y GameManager (todo conectado) y guarda la escena |
| **Reconstruir todo** | Igual, pero también vuelve a crear prefabs, materiales y sonidos (pierdes los cambios que les hayas hecho) |
| **Borrar objetos generados** | Quita de la escena los objetos `Nivel2_*` y los `Accesorio_*` del personaje |

- La primera vez que Unity compila el script te pregunta si quieres construir el nivel.
- Si faltan los *TMP Essential Resources*, los importa solo y continúa.
- Lo generado en la escena queda bajo `Nivel2_Sistemas`, `Nivel2_Escenario`, `Nivel2_Coleccionables`,
  `Nivel2_Obstaculos`, `Nivel2_Meta` y `Nivel2_UI`. Tu `Plane`, la luz y el `PlayerArmature` se conservan
  (al jugador se le añade `PlayerHealth`, un `AudioSource` y los accesorios).
- Prefabs en `Assets/Prefabs/Nivel2`, materiales en `Assets/materiales/Nivel2`, sonidos (.wav generados) en `Assets/Audio/Nivel2`.
  Si editas un prefab (ej. `Col_Corona`), cambian todas sus copias del nivel. Al volver a usar *Construir nivel*
  se respetan tus cambios en prefabs/materiales, pero se regeneran los objetos de la escena.

El resto de esta guía explica cómo está armado, por si quieres modificarlo a mano.

Scripts en `Assets/Scrips/Nivel2/`:

| Script | Va en | Qué hace |
|---|---|---|
| `GameManager.cs` | Objeto vacío `GameManager` | Puntos de estilo, HUD, mensajes, Game Over, Victoria y botones |
| `PlayerHealth.cs` | `PlayerArmature` | Glamour (vida), daño, parpadeo, empuje, caída al vacío, accesorios visuales |
| `FashionCollectible.cs` | Cada prenda/accesorio | Flota y gira; con `OnTriggerEnter` suma estilo y enciende el accesorio |
| `ObstacleDamage.cs` | Cada peligro | Resta glamour, empuja y da feedback; puede moverse o girar |
| `RunwayGoal.cs` | Trigger al final de la pasarela | Comprueba que llegas con vida y lanza la Victoria |

---

## 1. Tags

| Tag | ¿Obligatorio? | Dónde |
|---|---|---|
| `Player` | **Sí** (ya viene en el prefab) | Raíz de `PlayerArmature` |
| `Coleccionable`, `Obstaculo`, `Meta` | Opcional (solo para ordenar) | Los scripts detectan por componente, no por estos tags |

---

## 2. Jerarquía recomendada de la escena `nivel2`

```
nivel2
├── --- SISTEMAS ---
│   ├── GameManager            (GameManager + AudioSource)
│   └── EventSystem            (InputSystemUIInputModule)
├── --- JUGADOR ---
│   ├── PlayerArmature         (tag Player, CharacterController, ThirdPersonController, PlayerHealth, AudioSource)
│   │   └── …/Head/Acc_Corona, Acc_Lentes   (accesorios, DESACTIVADOS)
│   ├── Main Camera            (con CinemachineBrain)
│   └── PlayerFollowCamera     (prefab de Starter Assets → Tracking Target = PlayerCameraRoot)
├── --- ESCENARIO ---
│   ├── Terrain / Plane        (suelo, tag "suelo" si lo usas)
│   └── Ambientacion
│       ├── Arboles  (palmeras)
│       ├── Rocas
│       └── Decoracion  (sombrillas, flores, faroles; puedes usar el diorama de playa que ya tienes)
├── --- COLECCIONABLES ---
│   ├── Col_Bolso_01, Col_Lentes_01, Col_Corona_01, Col_Tacones_01 …
├── --- OBSTACULOS ---
│   ├── Obs_Lodo_01            (trigger, daño continuo)
│   ├── Obs_Pintura_01         (trigger, golpe + empuje)
│   ├── Obs_Rama_Giratoria     (modo Rotar)
│   └── Obs_Barrera_Movil_01   (modo IdaYVuelta)
├── --- META ---
│   └── Pasarela               (Cube rojo largo, collider SÓLIDO para caminar)
│       ├── MetaTrigger        (RunwayGoal + BoxCollider trigger al final)
│       └── Celebracion        (confeti, focos; DESACTIVADO)
└── Canvas_Nivel2              (ver punto 3)
```

> Tu escena `nivel2` todavía no tiene cámara que siga al jugador. Arrastra el prefab
> `Starter Assets/Runtime/ThirdPersonController/Prefabs/PlayerFollowCamera` a la escena, asígnale
> `PlayerArmature/PlayerCameraRoot` como *Tracking Target* y añade un `CinemachineBrain` a `Main Camera`
> (o usa el prefab `MainCamera` que ya trae el Brain).

**Ambientación (rúbrica):** con un *Terrain* usa *Paint Trees* (palmeras) y *Paint Details* (pasto/flores);
con un *Plane* coloca prefabs a mano. Las rocas y la decoración necesitan collider sólido si quieres que bloqueen el paso.

---

## 3. Interfaz (Canvas con TextMeshPro)

`GameObject > UI > Canvas`. La primera vez Unity pide **Import TMP Essentials**: acéptalo.

- Canvas: *Screen Space – Overlay*. Canvas Scaler: *Scale With Screen Size*, 1920×1080, Match 0.5.
- EventSystem: si aparece `StandaloneInputModule`, pulsa **Replace with InputSystemUIInputModule**.

```
Canvas_Nivel2
├── HUD                         ← hudPanel
│   ├── GlamourBar (Slider)     ← glamourSlider   (Interactable OFF, Transition None, borra "Handle Slide Area")
│   │   └── Fill Area/Fill      ← glamourFill
│   ├── GlamourText (TMP)       ← glamourText     ("Glamour: 100/100")
│   ├── StyleText (TMP)         ← styleText       ("Estilo: 0")
│   ├── ItemsText (TMP)         ← itemsText       ("Prendas: 0/8")
│   └── MessageText (TMP)       ← messageText     (centrado, arriba)
├── DamageFlash (Image)         ← damageFlash     (Stretch a pantalla completa, color rosa/rojo, alpha 0, Raycast Target OFF)
├── GameOverPanel (Image)       ← gameOverPanel   (fondo oscuro semitransparente)
│   ├── Titulo (TMP)            "¡OUTFIT ARRUINADO!"
│   ├── GameOverStats (TMP)     ← gameOverStatsText
│   ├── BtnReintentar (Button)  → OnClick: GameManager.RestartLevel
│   └── BtnMenu (Button)        → OnClick: GameManager.LoadMenu
└── VictoryPanel (Image)        ← victoryPanel
    ├── Titulo (TMP)            "¡NIVEL COMPLETADO!"
    ├── VictoryRank (TMP)       ← victoryRankText  ("Supermodelo / 4/5 estrellas")
    ├── VictoryStats (TMP)      ← victoryStatsText
    ├── BtnSiguiente (Button)   → OnClick: GameManager.LoadNextLevel
    ├── BtnRepetir (Button)     → OnClick: GameManager.RestartLevel
    └── BtnMenu (Button)        → OnClick: GameManager.LoadMenu
```

El orden importa: lo que está más abajo se dibuja encima (los paneles tapan el HUD y el destello).
No hace falta desactivar los paneles a mano: el GameManager los oculta al iniciar.

**Botones:** en cada Button, *On Click () → +*, arrastra el objeto `GameManager`, y elige
`GameManager > RestartLevel` (o `LoadMenu`, `LoadNextLevel`, `QuitGame`).

---

## 4. Conectar cada script en el Inspector

### GameManager (objeto vacío `GameManager`)
1. *Add Component* → `GameManager` y `AudioSource` (Play On Awake OFF).
2. **Player**: arrastra `PlayerArmature` (o déjalo vacío; lo busca por el tag `Player`).
3. **HUD / Paneles**: arrastra cada elemento del Canvas a su campo (ver el árbol de arriba).
4. **Escenas**: `Menu Scene Name = menu`; `Next Scene Name` vacío = vuelve al menú.
5. **Audio**: `Sfx Source` = el AudioSource; asigna `Victory Clip` (aplausos) y `Game Over Clip`.
6. Opciones: `End Panel Delay` (1 s), `Pause On End`, `Auto Restart On Game Over` (reinicia solo en lugar de mostrar botones), `Bonus Per Glamour Point`.

### PlayerHealth (en `PlayerArmature`)
1. *Add Component* → `PlayerHealth` (+ `AudioSource` opcional).
2. `Max Glamour = 100`, `Invulnerability Time = 1`, `Fall Death Height = -20` (por si cae al agua o fuera del mapa).
3. `Hurt Clip` / `Heal Clip` opcionales.
4. **Accesorios visuales (opcional):**
   - Busca el hueso `PlayerArmature/Skeleton/…/Head` y crea dentro un hijo `Acc_Corona` (modelo o un Cylinder dorado pequeño). **Quítale el collider.**
   - Igual con `Acc_Lentes` (Head), `Acc_Bolso` (mano: `Right_Hand`), `Acc_Tacones` (pies).
   - En `Accessory Slots` pulsa `+`: `Type = Corona`, `Visual = Acc_Corona`, etc.
   - Se ocultan solos al iniciar y se encienden al recoger el ítem del mismo tipo.

### FashionCollectible (cada prenda)
1. Crea el objeto (modelo 3D o primitiva con material dorado/rosa) → *Add Component* → `FashionCollectible`.
   Si no tiene collider, el script crea un `SphereCollider` y lo marca como **Is Trigger** automáticamente.
2. `Item Name` (texto del aviso), `Accessory Type`, `Style Points` (ej. Lentes 25, Bolso 40, Tacones 50, Corona 100).
3. `Glamour Restore` > 0 si quieres que cure (ej. un "perfume" que da +20).
4. `Pickup Clip` y `Pickup Effect Prefab` (partículas de brillo) opcionales.
5. Conviértelo en **prefab** y repártelo por el camino. El contador "Prendas: x/total" se calcula solo.

### ObstacleDamage (cada peligro)
1. Crea el objeto → *Add Component* → `ObstacleDamage` (si no tiene collider, crea un `BoxCollider` trigger).
2. Configuraciones sugeridas:

Obstáculos actuales del nivel (prefabs en `Assets/Prefabs/Nivel2/Obstaculos`):

| Peligro | Prefab | Damage | Knockback | Comportamiento |
|---|---|---|---|---|
| Esmalte de uñas derramado | `Obs_Esmalte` | 5 cada 0.5 s | 0 | `Damage Over Time` ✔ |
| Cangrejo | `Obs_Cangrejo` | 12 | 7 | `IdaYVuelta` (dir 1,0,0; dist 2.6; vel 1.5) |
| Máquina de coser (3 agujas) | `Obs_MaquinaAgujas` | 15 | 8 | Cada `Aguja` hija: `IdaYVuelta` vertical (dist 0.9; vel 2.4) |
| Tijeras gigantes | `Obs_Tijeras` | 20 | 10 | `Rotar` (0, 95, 0); se pueden saltar |
| Percha con vestido | `Obs_PerchaPendulo` | 20 | 12 | El hijo `Pendulo`: `Pendulo` (eje 0,0,1; 55°; vel 1.8) |
| Aspersor | `Obs_Aspersor` | 12 | 5 | `Intermittent` ✔ (1.6 s encendido / 2.2 s apagado); el chorro es `Active Visual` |

`Time Offset` desfasa obstáculos iguales para que no se muevan a la vez. Para volver a generarlos usa
**Nivel 2 > Cambiar obstáculos (reconstruye solo los obstáculos)**: no toca nada más de la escena.

3. `Hazard Name` es el texto del aviso ("¡Lodo! -5 Glamour"). `Hit Clip` y `Hit Effect Prefab` opcionales.
4. Pon el script en el **mismo objeto que tiene el collider**. Con varias barreras usa `Time Offset` distinto para desincronizarlas.
   Al seleccionar una barrera *IdaYVuelta*, la vista Scene dibuja su recorrido en magenta.

### RunwayGoal (meta)
1. Pasarela: *Cube* largo (ej. escala 3 × 0.2 × 15) con material rojo, collider **sólido** para caminar encima.
2. Dentro crea un hijo vacío `MetaTrigger` al final de la pasarela → *Add Component* → `RunwayGoal`
   (crea un `BoxCollider` trigger; ajústale el *Size*, ej. 3 × 3 × 1). **No lo pongas en el Cube del suelo**:
   el script convierte su collider en trigger y el jugador lo atravesaría.
3. `Required Style Points` = 0 o el mínimo para desfilar (si no llega, muestra "¡Te falta estilo…!").
4. `Activate On Victory`: arrastra `Celebracion` (confeti con *Particle System*, focos, público).
   Las partículas se ponen en tiempo no escalado solas, así siguen animándose aunque el juego quede en pausa.

---

## 5. Build Profiles

`File > Build Profiles > Scene List` debe contener: `menu`, `SampleScene`, `nivel2`.
Ahora mismo **`menu` no está en la lista**: añádela, o el botón "Menú" mostrará un error en la consola.

---

## 6. Checklist de prueba

- [ ] El HUD muestra Glamour 100/100, Estilo 0, Prendas 0/N.
- [ ] Al recoger un ítem suben los puntos, aparece "+X Estilo (…)" y, si hay slot, se enciende el accesorio.
- [ ] El lodo resta poco a poco; la pintura/rama/barrera restan, empujan, el personaje parpadea y la pantalla destella.
- [ ] Con glamour 0 (o al caer al vacío) aparece Game Over; "Reintentar" recarga el nivel.
- [ ] Al llegar vivo a la meta: confeti, panel de Victoria con puntaje final, rango y tiempo.
- [ ] Los botones responden (el cursor se libera al terminar el nivel).

## 7. Problemas comunes

| Síntoma | Causa / solución |
|---|---|
| No recoge ni recibe daño | Falta tag `Player` en la raíz del PlayerArmature, o el collider no es trigger, o el script está en un objeto distinto al del collider |
| Los textos se ven como cuadros | No importaste *TMP Essentials* |
| Los botones no hacen clic | Falta EventSystem, o tiene `StandaloneInputModule` en vez de `InputSystemUIInputModule`, o `DamageFlash` tiene Raycast Target activo |
| El jugador atraviesa la pasarela | Pusiste `RunwayGoal` en el Cube del suelo; muévelo a un hijo `MetaTrigger` |
| Al reiniciar todo sigue congelado | Recarga siempre con los botones del GameManager (restauran `Time.timeScale = 1`) |
| La cámara no sigue al jugador | Falta `PlayerFollowCamera` + `CinemachineBrain` (ver punto 2) |
