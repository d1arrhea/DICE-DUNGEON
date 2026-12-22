using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

public sealed class DiceDungeon : MonoBehaviour
{
    enum Face { Heart, Bridge, Hammer, Shield, Gear, Magnet }
    enum Kind { Wall, Fragile, Spike, Box, Plate, Gate, Rune, RuneGate, Pit, Anchor, Heal }
    enum ScreenState { Menu, Playing, Paused, Won }

    [Serializable] sealed class Tile
    {
        public Kind kind;
        public Vector2Int cell;
        public bool done;
        public int channel;
        public Tile(Kind type, int x, int z, int link = -1) { kind = type; cell = new Vector2Int(x, z); channel = link; }
        public Tile Copy() { return new Tile(kind, cell.x, cell.y, channel) { done = done }; }
    }
    sealed class Level
    {
        public string name, hint;
        public int width, height;
        public Vector2Int start, exit;
        public List<Tile> tiles = new List<Tile>();
        public Level(string name, string hint, int w, int h, int sx, int sz, int ex, int ez)
        {
            this.name = name; this.hint = hint; width = w; height = h;
            start = new Vector2Int(sx, sz); exit = new Vector2Int(ex, ez);
        }
        public Level Add(Kind kind, int x, int z, int channel = -1) { tiles.Add(new Tile(kind, x, z, channel)); return this; }
    }
    sealed class Snapshot
    {
        public Vector2Int cell;
        public Face[] faces;
        public Quaternion rotation;
        public List<Tile> tiles;
        public int health, moves;
    }

    static readonly Vector2Int North = Vector2Int.up, South = Vector2Int.down, East = Vector2Int.right, West = Vector2Int.left;
    static readonly Color Ink = new Color(.075f,.065f,.15f), Cream = new Color(1f,.91f,.72f);
    static readonly Color[] FaceColors = { new Color(.13f,.72f,.28f), new Color(.05f,.79f,.84f), new Color(.96f,.16f,.21f), new Color(.13f,.37f,.92f), new Color(1f,.73f,.08f), new Color(.66f,.22f,.93f) };
    static readonly string[] FaceNames = { "ЛЕЧЕНИЕ", "МОСТ", "МОЛОТ", "ЩИТ", "РУНЫ", "МАГНИТ" };
    readonly Dictionary<Color, Material> materials = new Dictionary<Color, Material>();
    Material opaqueTemplate;
    Mesh roundedDiceMesh;
    readonly Stack<Snapshot> history = new Stack<Snapshot>();
    List<Level> levels;
    List<Tile> tiles;
    Face[] faces;
    Vector2Int cell;
    Quaternion rotation;
    Transform board, foundation, player, cube, aura, playerShadow;
    int foundationRoom = -1;
    Camera cam;
    Vector3 cameraFocus, roomCenter;
    float overviewSize;
    bool overview;
    static readonly Vector3 CameraOffset = new Vector3(8.5f,12,-10.5f);
    static readonly Color[] RoomThemes = { new Color(.53f,.43f,.66f), new Color(.29f,.55f,.49f), new Color(.40f,.48f,.65f), new Color(.55f,.40f,.61f), new Color(.34f,.38f,.66f), new Color(.57f,.36f,.51f) };
    AudioSource audioSource;
    ScreenState state = ScreenState.Menu;
    int levelIndex, health, entryHealth, moves, deaths;
    float elapsed, noticeUntil;
    string notice = "";
    bool moving;
    GUIStyle titleStyle, bodyStyle, smallStyle, buttonStyle;
    Font uiFont;
    Level Current => levels[levelIndex];
    Face Active => faces[0];

    void Awake()
    {
        Application.targetFrameRate = 60;
        uiFont = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Arial" }, 20);
        levels = MakeLevels();
        RenderSettings.ambientLight = new Color(.52f,.47f,.66f);
        RenderSettings.fog = false;
        cam = new GameObject("Isometric Camera").AddComponent<Camera>();
        cam.tag = "MainCamera"; cam.orthographic = true; cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(.085f,.075f,.16f);
        cam.gameObject.AddComponent<AudioListener>();
        var light = new GameObject("Sunlight").AddComponent<Light>();
        light.type = LightType.Directional; light.color = new Color(1f,.86f,.69f); light.intensity = 1.15f;
        light.transform.rotation = Quaternion.Euler(53,-35,0); light.shadows = LightShadows.Soft;
        var fill = new GameObject("Lavender fill").AddComponent<Light>();
        fill.type = LightType.Directional; fill.color = new Color(.5f,.64f,1f); fill.intensity = .55f; fill.transform.rotation = Quaternion.Euler(28,145,0);
        audioSource = gameObject.AddComponent<AudioSource>(); audioSource.playOnAwake = false;
        LoadLevel(0,3); state = ScreenState.Menu;
    }

    List<Level> MakeLevels()
    {
        // Maps are listed from the southern entrance to the northern exit.
        Level Map(string name, string hint, params string[] rows)
        {
            var level = new Level(name, hint, rows[0].Length, rows.Length, 0, 0, 0, 0);
            int starts=0, exits=0;
            for (int z = 0; z < rows.Length; z++)
            {
                if (rows[z].Length != level.width) throw new InvalidOperationException("Invalid map: " + name);
                for (int x = 0; x < level.width; x++)
                {
                    switch (rows[z][x])
                    {
                        case 'S': level.start = new Vector2Int(x, z); starts++; break;
                        case 'E': level.exit = new Vector2Int(x, z); exits++; break;
                        case '#': level.Add(Kind.Wall, x, z); break;
                        case 'F': level.Add(Kind.Fragile, x, z); break;
                        case '^': level.Add(Kind.Spike, x, z); break;
                        case 'B': level.Add(Kind.Box, x, z); break;
                        case 'P': level.Add(Kind.Plate, x, z); break;
                        case 'R': level.Add(Kind.Rune, x, z); break;
                        case '~': level.Add(Kind.Pit, x, z); break;
                        case 'A': level.Add(Kind.Anchor, x, z); break;
                        case 'H': level.Add(Kind.Heal, x, z); break;
                        case '.': break;
                        default:
                            var symbol=rows[z][x];
                            if(symbol>='a' && symbol<='f') level.Add(Kind.Plate,x,z,symbol-'a');
                            else if(symbol>='1' && symbol<='6') level.Add(Kind.Gate,x,z,symbol-'1');
                            else if(symbol>='g' && symbol<='l' && symbol!='h') level.Add(Kind.Rune,x,z,symbol-'g');
                            else if(symbol>='G' && symbol<='L' && symbol!='H') level.Add(Kind.RuneGate,x,z,symbol-'G');
                            else throw new InvalidOperationException("Unknown map tile: " + symbol + " in " + name);
                            break;
                    }
                }
            }
            if(starts!=1 || exits!=1 || !level.tiles.Any(t=>t.kind==Kind.Rune))
                throw new InvalidOperationException("A room needs one entrance, one exit and at least one rune: " + name);
            foreach(var gate in level.tiles.Where(t=>t.kind==Kind.Gate))
                if(!level.tiles.Any(t=>t.kind==Kind.Plate && t.channel==gate.channel))
                    throw new InvalidOperationException("Gate has no magnetic plate: " + name);
            foreach(var gate in level.tiles.Where(t=>t.kind==Kind.RuneGate))
                if(!level.tiles.Any(t=>t.kind==Kind.Rune && t.channel==gate.channel))
                    throw new InvalidOperationException("Gate has no linked rune: " + name);
            return level;
        }

        var a = Map("Каменная учебная палата", "Разруши красной гранью единственную преграду. Жёлтая руна откроет выход.",
            "#######",
            "#S..###",
            "#...###",
            "##F####",
            "#.....#",
            "#..#..#",
            "#...R.#",
            "#....E#",
            "#######");
        var b = Map("Зал испытания щита", "Три узких прохода с шипами. Заранее готовь синюю грань; зелёная плита восстановит здоровье.",
            "#########",
            "#S......#",
            "#.......#",
            "###^#####",
            "#.......#",
            "#..###..#",
            "#.......#",
            "##^######",
            "#.......#",
            "#...#...#",
            "######^##",
            "#..H....#",
            "#R.....E#",
            "#########");
        var c = Map("Мастерская с тремя преградами", "Ящики открывают доступ к первой руне. Она откроет зал с мостом, ведущим ко второй руне.",
            "###########",
            "#S....#####",
            "#.....#####",
            "#..aB.#####",
            "#..#..#####",
            "####1######",
            "#.........#",
            "#..b..B...#",
            "#...#.....#",
            "#.....#...#",
            "#####2#####",
            "###.g...###",
            "###.....###",
            "#####G#####",
            "#.........#",
            "#....A....#",
            "#~~~~~~~~~#",
            "#~~~~~~~~~#",
            "#.........#",
            "#..R.#....#",
            "#.........#",
            "########.##",
            "#.......E.#",
            "###########");
        var d = Map("Храм сцепления", "Каждая жёлтая руна завершает испытание и открывает путь к следующему залу.",
            "##########",
            "#S..######",
            "#...######",
            "###F######",
            "#....#####",
            "#...aB####",
            "#....#####",
            "##1#######",
            "#...#...##",
            "#.g.#...##",
            "#.......##",
            "######G###",
            "######F###",
            "#......###",
            "#......###",
            "#....b..B#",
            "#......###",
            "#......###",
            "#2########",
            "#.....####",
            "#..#i.####",
            "#.....####",
            "###I######",
            "##...#####",
            "####F#####",
            "#..#...###",
            "#.R#...###",
            "#......###",
            "#####^####",
            "####..E###",
            "##########");
        var e = Map("Архипелаг", "Каждая переправа открывает путь к отдельной руне. После активации всех рун найди выход.",
            "###########",
            "##S.#..####",
            "##..#..####",
            "##.....####",
            "##.A...####",
            "#~~~~~~~~~#",
            "#~~~~~~~~~#",
            "###..######",
            "##...#g.###",
            "##......###",
            "######G####",
            "#####H..###",
            "#####.A.###",
            "#~~~~~~~~~#",
            "#~~~~~~~~~#",
            "######^.###",
            "####.....##",
            "#####^##^##",
            "####i....##",
            "####.....##",
            "#######I###",
            "######...##",
            "######.A.##",
            "#~~~~~~~~~#",
            "#~~~~~~~~~#",
            "#####.....#",
            "#####..#..#",
            "#####..#R.#",
            "#####.....#",
            "########F##",
            "#######...#",
            "#######..E#",
            "###########");
        var f = Map("Сердце подземелья", "Четыре руны разделены испытаниями. Открой каждую секцию и только затем финальный выход.",
            "#############",
            "#.S..########",
            "#....########",
            "#....########",
            "####F########",
            "#.....#.#####",
            "#...aB#.#####",
            "#.....#.#####",
            "#.......#####",
            "#######1#####",
            "#####..^#..##",
            "#####...#..##",
            "#####....g.##",
            "#####......##",
            "#####G#######",
            "###..F....###",
            "####^###^####",
            "###.......###",
            "###.....A.###",
            "#~~~~~~~~~~~#",
            "#~~~~~~~~~~~#",
            "#######.^..##",
            "#######.i..##",
            "#######....##",
            "##########I##",
            "#####......##",
            "#####...b..B#",
            "#####......##",
            "#####......##",
            "#####......##",
            "#######2#####",
            "#####....####",
            "#####.R..####",
            "#####....####",
            "#######F#####",
            "#####......##",
            "#####..#.R.##",
            "#####......##",
            "#########^###",
            "########...##",
            "########..E##",
            "#############");
        return new List<Level> { a,b,c,d,e,f };
    }

    void LoadLevel(int index,int startingHealth)
    {
        StopAllCoroutines(); moving = false; levelIndex = index; cell = Current.start;
        faces = new[] { Face.Heart, Face.Bridge, Face.Hammer, Face.Shield, Face.Gear, Face.Magnet };
        rotation = Quaternion.identity;
        entryHealth = Mathf.Clamp(startingHealth,1,3);
        health = entryHealth;
        history.Clear();
        tiles = Current.tiles.Select(t => t.Copy()).ToList();
        DrawRoom(); DrawPlayer();
        roomCenter = new Vector3((Current.width-1)/2f,0,(Current.height-1)/2f);
        overviewSize = Mathf.Max(Current.width, Current.height)*.56f+1.35f;
        overview = false;
        cameraFocus = state==ScreenState.Menu ? roomCenter : At(cell,.3f);
        cam.transform.position = cameraFocus + CameraOffset;
        cam.transform.LookAt(cameraFocus);
        cam.backgroundColor=Color.Lerp(RoomThemes[levelIndex],Ink,.82f);
        cam.orthographicSize = state==ScreenState.Menu ? overviewSize : Mathf.Min(6.6f,overviewSize);
        Say(Current.hint, 5f);
    }

    Material Mat(Color color)
    {
        if (materials.TryGetValue(color, out var material)) return material;
        if(!opaqueTemplate) opaqueTemplate=Resources.Load<Material>("DiceOpaque");
        material=opaqueTemplate?new Material(opaqueTemplate):new Material(Shader.Find("Standard") ?? Shader.Find("Diffuse"));
        material.color = new Color(color.r,color.g,color.b,1f);
        if (material.HasProperty("_Mode")) material.SetFloat("_Mode", 0f);
        if (material.HasProperty("_SrcBlend")) material.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One);
        if (material.HasProperty("_DstBlend")) material.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.Zero);
        if (material.HasProperty("_ZWrite")) material.SetInt("_ZWrite", 1);
        material.DisableKeyword("_ALPHATEST_ON");
        material.DisableKeyword("_ALPHABLEND_ON");
        material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        material.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;
        if (material.HasProperty("_Glossiness")) material.SetFloat("_Glossiness", .30f);
        if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0);
        materials[color] = material; return material;
    }
    GameObject Shape(PrimitiveType type, Transform parent, Vector3 pos, Vector3 size, Color color, string label = "")
    {
        var go = GameObject.CreatePrimitive(type); go.name = string.IsNullOrEmpty(label) ? type.ToString() : label;
        go.transform.SetParent(parent,false); go.transform.localPosition = pos; go.transform.localScale = size;
        go.GetComponent<Renderer>().sharedMaterial = Mat(color);
        var collider = go.GetComponent<Collider>(); if (collider) Destroy(collider);
        return go;
    }
    void Block(Transform parent, Vector3 position, Vector3 size, Color color, string label = "") => Shape(PrimitiveType.Cube,parent,position,size,color,label);
    void Ball(Transform parent, Vector3 position, float size, Color color) => Shape(PrimitiveType.Sphere,parent,position,Vector3.one*size,color);
    Vector3 At(Vector2Int p, float y = 0) => new Vector3(p.x,y,p.y);
    Color Stone(int x, int z) => RoomThemes[levelIndex] * ((x+z)%2==0 ? .82f : 1f);
    bool Has(Kind kind, Vector2Int at) => tiles.Any(t=>t.kind==kind && t.cell==at && !t.done);
    bool BridgeAt(Vector2Int p) => tiles.Any(t=>t.kind==Kind.Anchor && t.done && t.cell.x==p.x && p.y>t.cell.y && p.y-t.cell.y<=2);
    bool InBounds(Vector2Int p) => p.x>=0 && p.y>=0 && p.x<Current.width && p.y<Current.height;
    bool VisibleCell(Vector2Int p)
    {
        if(!InBounds(p))return false;
        if(!Has(Kind.Wall,p))return true;
        return new[]{North,South,East,West}.Any(d=>InBounds(p+d) && !Has(Kind.Wall,p+d));
    }
    bool Blocked(Vector2Int p) => !InBounds(p) || Has(Kind.Wall,p) || Has(Kind.Fragile,p) || Has(Kind.Box,p) || Has(Kind.Gate,p) || Has(Kind.RuneGate,p) || (p==Current.exit && !Complete());
    bool PitAt(Vector2Int p) => Has(Kind.Pit,p) && !BridgeAt(p);
    bool PlateOn(Tile t) => Has(Kind.Box,t.cell);
    int Remaining() => tiles.Count(t => t.kind==Kind.Rune && !t.done);
    bool Complete() => Remaining()==0;

    bool ActivateMagneticPlates()
    {
        bool opened=false;
        foreach(var plate in tiles.Where(t=>t.kind==Kind.Plate && !t.done && PlateOn(t)))
        {
            plate.done=true;
            foreach(var gate in tiles.Where(t=>t.kind==Kind.Gate && t.channel==plate.channel))
            {
                gate.done=true;
                opened=true;
            }
        }
        return opened;
    }

    void DrawRoom()
    {
        if (board) { board.gameObject.SetActive(false); Destroy(board.gameObject); }
        if (!foundation || foundationRoom!=levelIndex)
        {
            if(foundation){foundation.gameObject.SetActive(false);Destroy(foundation.gameObject);}
            foundation=new GameObject("Room - "+Current.name).transform;
            foundationRoom=levelIndex;
            board=foundation;
            BuildStaticRoom();
        }
        board = new GameObject("Interactive objects").transform;
        board.SetParent(foundation,false);
        var dark = new Color(.18f,.14f,.34f); var gold = new Color(.98f,.7f,.28f);
        foreach(var pit in tiles.Where(t=>t.kind==Kind.Pit && BridgeAt(t.cell)))
        {
            Block(board,At(pit.cell,-.13f),new Vector3(.95f,.25f,.95f),FaceColors[(int)Face.Bridge],"Bridge tile");
        }
        foreach (var t in tiles)
        {
            var p=At(t.cell);
            switch(t.kind)
            {
                case Kind.Fragile:
                    if (!t.done) { Pillar(p,FaceColors[(int)Face.Hammer]); } break;
                case Kind.Box:
                    Block(board,p+Vector3.up*.39f,new Vector3(.68f,.78f,.68f),FaceColors[(int)Face.Magnet],"Metal crate");
                    Block(board,p+Vector3.up*.79f,new Vector3(.72f,.09f,.72f),new Color(.83f,.77f,.95f)); break;
                case Kind.Plate: Pad(p,FaceColors[5],t.done || PlateOn(t)); break;
                case Kind.Gate:
                case Kind.RuneGate: DrawLinkedGate(t); break;
                case Kind.Rune: Pad(p,FaceColors[4],t.done); break;
                case Kind.Anchor: Pad(p,FaceColors[1],t.done); break;
                case Kind.Heal: Pad(p,FaceColors[0],t.done); break;
            }
        }
        foreach(var gate in tiles.Where(t=>t.kind==Kind.Gate || t.kind==Kind.RuneGate))
        {
            var sourceKind=gate.kind==Kind.Gate?Kind.Plate:Kind.Rune;
            var source=tiles.FirstOrDefault(t=>t.kind==sourceKind && t.channel==gate.channel);
            if(source!=null) DrawMechanismLink(source,gate);
        }
        var exit = At(Current.exit);
        var gateColor = Complete()? FaceColors[0]: gold;
        Block(board,exit+new Vector3(-.43f,.65f,.4f),new Vector3(.2f,1.3f,.25f),gold);
        Block(board,exit+new Vector3(.43f,.65f,.4f),new Vector3(.2f,1.3f,.25f),gold);
        Block(board,exit+new Vector3(0,1.27f,.4f),new Vector3(1.04f,.22f,.32f),gold);
        if (!Complete()) Block(board,exit+new Vector3(0,.63f,.4f),new Vector3(.67f,1.1f,.18f),dark);
        Pad(exit,gateColor,Complete());
        if(levelIndex==levels.Count-1)
        {
            var faceCenter=exit+new Vector3(0,1.42f,.38f);
            foreach(float offset in new[]{-.21f,.21f})
            {
                Shape(PrimitiveType.Sphere,board,faceCenter+new Vector3(offset,0,-.17f),new Vector3(.20f,.22f,.13f),Cream);
                Shape(PrimitiveType.Sphere,board,faceCenter+new Vector3(offset,0,-.25f),new Vector3(.08f,.1f,.05f),Ink);
            }
            Shape(PrimitiveType.Sphere,board,faceCenter+new Vector3(0,-.21f,-.21f),new Vector3(.23f,.08f,.08f),Ink);
        }
    }

    void DrawMechanismLink(Tile plate,Tile gate)
    {
        var source=At(plate.cell,.045f); var target=At(gate.cell,.045f);
        var trace=new GameObject("Mechanism connection"); trace.transform.SetParent(board,false);
        var line=trace.AddComponent<LineRenderer>();
        line.useWorldSpace=false;
        var color=FaceColors[(int)(gate.kind==Kind.Gate?Face.Magnet:Face.Gear)];
        line.sharedMaterial=Mat(gate.done?color:Color.Lerp(color,Ink,.4f));
        line.startWidth=.055f; line.endWidth=.055f;
        line.alignment=LineAlignment.TransformZ;
        trace.transform.localRotation=Quaternion.Euler(90,0,0);
        line.positionCount=3;
        // The trace is drawn in the floor plane and remains behind the solid obstacles.
        line.SetPosition(0,trace.transform.InverseTransformPoint(source));
        line.SetPosition(1,trace.transform.InverseTransformPoint(new Vector3(target.x,source.y,source.z)));
        line.SetPosition(2,trace.transform.InverseTransformPoint(target));
    }

    void DrawLinkedGate(Tile gate)
    {
        var p=At(gate.cell);
        var along=Has(Kind.Wall,gate.cell+East) || Has(Kind.Wall,gate.cell+West)? Vector3.right : Vector3.forward;
        var across=new Vector3(along.z,0,along.x);
        var color=FaceColors[(int)(gate.kind==Kind.Gate?Face.Magnet:Face.Gear)];
        var tint=gate.done? Color.Lerp(color,FaceColors[0],.45f):color;
        foreach(float side in new[]{-.42f,.42f})
        {
            Block(board,p+along*side+Vector3.up*.39f,new Vector3(.16f,.78f,.16f),color,"Linked gate frame");
            Ball(board,p+along*side+Vector3.up*.81f,.16f,tint);
        }
        if(!gate.done)
        {
            for(int i=-1;i<=1;i++) Block(board,p+along*i*.22f+Vector3.up*.48f,new Vector3(.12f,.96f,.12f),color,"Closed gate bar");
            Block(board,p+Vector3.up*.55f,along*.78f+across*.13f+Vector3.up*.12f,color);
        }
        else Pad(p,color,true);
    }

    void BuildStaticRoom()
    {
        var dark = new Color(.18f,.14f,.34f); var gold = new Color(.98f,.7f,.28f);
        for (int x=0;x<Current.width;x++) for (int z=0;z<Current.height;z++)
        {
            var p=new Vector2Int(x,z);
            if(!VisibleCell(p)) continue;
            if(Has(Kind.Pit,p)) continue;
            Block(board,At(p,-.47f),new Vector3(1f,.44f,1f),dark,"Foundation block");
            Block(board,At(p,-.13f),new Vector3(.95f,.25f,.95f),Stone(x,z),"Floor tile");
        }
        foreach(var tile in tiles)
        {
            var p=At(tile.cell);
            if(tile.kind==Kind.Wall && VisibleCell(tile.cell)) Pillar(p,new Color(.26f,.22f,.43f),.52f);
            else if(tile.kind==Kind.Spike)
            {
                Block(board,p+Vector3.up*.025f,new Vector3(.9f,.06f,.9f),new Color(.23f,.22f,.38f));
                for(int i=0;i<4;i++)
                {
                    float x=(i%2-.5f)*.38f,z=(i/2-.5f)*.38f;
                    Shape(PrimitiveType.Capsule,board,p+new Vector3(x,.2f,z),new Vector3(.16f,.24f,.16f),new Color(.88f,.72f,.81f));
                }
            }
        }
        DecorateRoom();
        foreach(var end in new[]{Current.start,Current.exit})
        {
            var corner=At(end)+new Vector3(-.48f,0,.4f);
            Shape(PrimitiveType.Cylinder,board,corner+Vector3.up*.4f,new Vector3(.22f,.4f,.22f),gold); Ball(board,corner+Vector3.up*.96f,.3f,FaceColors[1]);
        }
    }
    void DecorateRoom()
    {
        var accent=RoomThemes[levelIndex];
        var stone=Color.Lerp(accent,Ink,.43f);
        var brass=new Color(.91f,.65f,.26f);
        float back=Current.height-.14f;
        // The tall scenery stays behind the playing field so the dice and routes remain visible.
        for(int i=1;i<Current.width-1;i+=3)
        {
            if(!VisibleCell(new Vector2Int(i,Current.height-1)))continue;
            var p=new Vector3(i,-.05f,back);
            if(levelIndex==0 || levelIndex==5)
            {
                Block(board,p+Vector3.up*.12f,new Vector3(.82f,.24f,.62f),stone);
                for(int course=0;course<3;course++)
                    Block(board,p+new Vector3(0,.39f+course*.44f,0),new Vector3(.61f,.41f,.58f),Color.Lerp(stone,accent,course*.09f));
                Block(board,p+Vector3.up*1.72f,new Vector3(.82f,.2f,.74f),stone);
                if(levelIndex==5)
                {
                    Shape(PrimitiveType.Cylinder,board,p+Vector3.up*1.88f,new Vector3(.4f,.12f,.4f),brass);
                    Ball(board,p+Vector3.up*2.15f,.39f,FaceColors[1]);
                }
                else if(i%2==1)
                {
                    var rubble=Shape(PrimitiveType.Cube,board,p+new Vector3(.48f,.19f,.15f),new Vector3(.36f,.3f,.42f),stone);
                    rubble.transform.localRotation=Quaternion.Euler(6,30,12);
                }
            }
            else if(levelIndex==1)
            {
                Block(board,p+Vector3.up*.14f,new Vector3(1.0f,.26f,.64f),stone);
                for(int leaf=0;leaf<5;leaf++)
                {
                    var a=leaf*Mathf.PI*2/5;
                    var foliage=Shape(PrimitiveType.Sphere,board,p+new Vector3(Mathf.Cos(a)*.24f,.5f+leaf*.05f,Mathf.Sin(a)*.17f),new Vector3(.28f,.8f,.17f),Color.Lerp(new Color(.12f,.43f,.31f),new Color(.44f,.76f,.36f),leaf*.19f));
                    foliage.transform.localRotation=Quaternion.Euler(0,leaf*72,Mathf.Cos(a)*37);
                }
            }
            else if(levelIndex==2 || levelIndex==3)
            {
                var pedestal=p+Vector3.up*.14f;
                Block(board,pedestal,new Vector3(.92f,.27f,.64f),stone);
                Shape(PrimitiveType.Cylinder,board,p+Vector3.up*.8f,new Vector3(.54f,.65f,.54f),brass);
                Shape(PrimitiveType.Cylinder,board,p+Vector3.up*1.48f,new Vector3(.7f,.1f,.7f),stone);
                Ball(board,p+Vector3.up*1.68f,.4f,Color.Lerp(accent,Cream,.1f));
                for(int band=0;band<3;band++)
                    Shape(PrimitiveType.Cylinder,board,p+Vector3.up*(.44f+band*.35f),new Vector3(.62f,.075f,.62f),stone);
            }
            else
            {
                for(int shard=0;shard<3;shard++)
                {
                    float height=.62f+shard*.35f;
                    var crystal=Shape(PrimitiveType.Cube,board,p+new Vector3((shard-1)*.27f,height/2,0),new Vector3(.27f,height,.27f),Color.Lerp(accent,FaceColors[1],.45f+shard*.19f));
                    crystal.transform.localRotation=Quaternion.Euler(0,45,shard==0?-23:shard==2?23:0);
                }
            }
        }
        for(int i=0;i<Current.height;i++)
        {
            if(i%2!=0)continue;
            var visible=Enumerable.Range(0,Current.width).Where(x=>VisibleCell(new Vector2Int(x,i))).ToArray();
            if(visible.Length==0)continue;
            var p=new Vector3(visible[0]-.67f,-.1f,i);
            if(levelIndex==1)
            {
                Shape(PrimitiveType.Cylinder,board,p+Vector3.up*.27f,new Vector3(.12f,.25f,.12f),new Color(.25f,.7f,.45f));
                Shape(PrimitiveType.Sphere,board,p+Vector3.up*.57f,new Vector3(.54f,.22f,.54f),new Color(.98f,.54f,.42f));
                Ball(board,p+new Vector3(.11f,.68f,.08f),.10f,Cream);
            }
            else if(levelIndex==2||levelIndex==3)
            {
                var gear=Shape(PrimitiveType.Cylinder,board,p+Vector3.up*.37f,new Vector3(.57f,.15f,.57f),new Color(.95f,.71f,.28f));
                for(int tooth=0;tooth<8;tooth++)
                {
                    var a=tooth*Mathf.PI/4f; var toothObj=Shape(PrimitiveType.Cube,board,p+new Vector3(Mathf.Cos(a)*.35f,.37f,Mathf.Sin(a)*.35f),new Vector3(.19f,.17f,.24f),new Color(.95f,.71f,.28f));
                    toothObj.transform.localRotation=Quaternion.Euler(0,-tooth*45,0);
                }
                Ball(board,p+Vector3.up*.52f,.18f,Ink);
            }
            else
            {
                for(int crystal=0;crystal<3;crystal++)
                {
                    var height=.35f+crystal*.18f; var item=Shape(PrimitiveType.Cube,board,p+new Vector3((crystal-1)*.19f,height*.5f,0),new Vector3(.17f,height,.17f),Color.Lerp(accent,FaceColors[1],.62f));
                    item.transform.localRotation=Quaternion.Euler(0,35,crystal==0?18:crystal==2?-18:0);
                }
            }
            var opposite=new Vector3(visible[visible.Length-1]+.67f,-.05f,i+.35f);
            if(i%4==0)
            {
                Block(board,opposite+Vector3.up*.27f,new Vector3(.38f,.52f,.38f),new Color(.22f,.17f,.37f));
                Ball(board,opposite+Vector3.up*.65f,.23f,new Color(1f,.64f,.25f));
                Ball(board,opposite+Vector3.up*.77f,.13f,new Color(1f,.87f,.49f));
            }
            else Ball(board,opposite+Vector3.up*.1f,.24f,Color.Lerp(accent,Ink,.24f));
        }
    }
    void Pillar(Vector3 p,Color color,float height=1f)
    {
        for(int i=0;i<2;i++) Block(board,p+Vector3.up*(.24f+i*.46f)*height,new Vector3(.9f,.44f*height,.9f),color);
        Block(board,p+Vector3.up*.92f*height,new Vector3(.95f,.12f*height,.95f),color*1.16f);
    }
    void Pad(Vector3 p,Color color,bool active)
    {
        Block(board,p+Vector3.up*.035f,new Vector3(.86f,.08f,.86f),Ink);
        Shape(PrimitiveType.Cylinder,board,p+Vector3.up*.075f,new Vector3(.70f,.035f,.70f),color);
        if(active) Shape(PrimitiveType.Cylinder,board,p+Vector3.up*.105f,new Vector3(.46f,.022f,.46f),Cream);
    }

    void DrawPlayer()
    {
        if (player) { player.gameObject.SetActive(false); Destroy(player.gameObject); }
        player = new GameObject("Living dice").transform;
        cube=new GameObject("Rolling body").transform; cube.SetParent(player,false);
        var meshFilter=cube.gameObject.AddComponent<MeshFilter>();
        meshFilter.sharedMesh=roundedDiceMesh ? roundedDiceMesh : roundedDiceMesh=CreateRoundedDiceMesh();
        cube.gameObject.AddComponent<MeshRenderer>().sharedMaterials=FaceColors.Select(Mat).ToArray();
        player.position=At(cell,.5f); cube.rotation=rotation;
        playerShadow=Shape(PrimitiveType.Cylinder,player,new Vector3(0,-.48f,0),new Vector3(.96f,.008f,.96f),Ink,"Contact shadow").transform;
        aura=Shape(PrimitiveType.Cylinder,player,new Vector3(0,-.485f,0),new Vector3(1.10f,.006f,1.10f),FaceColors[(int)Active],"Active face color").transform;
    }

    // Sample a solid rounded cube with six separately colored surfaces. The
    // rounded part is a real mesh and all surface materials write depth.
    Mesh CreateRoundedDiceMesh()
    {
        const float half=.475f, radius=.11f, inner=half-radius;
        const int subdivisions=12;
        var vertices=new List<Vector3>();
        var normals=new List<Vector3>();
        var sides=new List<int[]>();
        Vector3[] directions={Vector3.down,Vector3.up,Vector3.forward,Vector3.back,Vector3.right,Vector3.left};
        foreach(var direction in directions)
        {
            var basis=Quaternion.LookRotation(direction,Mathf.Abs(direction.y)>.5f?Vector3.forward:Vector3.up);
            var right=basis*Vector3.right; var up=basis*Vector3.up;
            int offset=vertices.Count;
            for(int y=0;y<=subdivisions;y++) for(int x=0;x<=subdivisions;x++)
            {
                var p=direction*half+right*Mathf.Lerp(-half,half,x/(float)subdivisions)+up*Mathf.Lerp(-half,half,y/(float)subdivisions);
                var inside=new Vector3(Mathf.Clamp(p.x,-inner,inner),Mathf.Clamp(p.y,-inner,inner),Mathf.Clamp(p.z,-inner,inner));
                var normal=(p-inside).normalized;
                vertices.Add(inside+normal*radius); normals.Add(normal);
            }
            var triangles=new List<int>();
            for(int y=0;y<subdivisions;y++) for(int x=0;x<subdivisions;x++)
            {
                int a=offset+y*(subdivisions+1)+x, b=a+1, c=a+subdivisions+1, d=c+1;
                triangles.AddRange(new[]{a,b,c,b,d,c});
            }
            sides.Add(triangles.ToArray());
        }
        var mesh=new Mesh { name="Solid rounded dice" };
        mesh.SetVertices(vertices); mesh.SetNormals(normals); mesh.subMeshCount=6;
        for(int i=0;i<sides.Count;i++) mesh.SetTriangles(sides[i],i);
        mesh.RecalculateBounds(); return mesh;
    }
    void LateUpdate()
    {
        if (!player || !cam) return;
        if(playerShadow) playerShadow.position=new Vector3(player.position.x,.033f,player.position.z);
        if(aura) aura.position=new Vector3(player.position.x,.027f,player.position.z);
        bool showRoom=overview || state==ScreenState.Menu || state==ScreenState.Won;
        var target=showRoom ? roomCenter : new Vector3(player.position.x,.3f,player.position.z);
        float blend=1f-Mathf.Exp(-7f*Time.unscaledDeltaTime);
        cameraFocus=Vector3.Lerp(cameraFocus,target,blend);
        cam.transform.position=cameraFocus+CameraOffset;
        cam.transform.LookAt(cameraFocus);
        cam.orthographicSize=Mathf.Lerp(cam.orthographicSize,showRoom?overviewSize:Mathf.Min(6.6f,overviewSize),blend);
    }

    Face[] Rolled(Vector2Int d)
    {
        var next=(Face[])faces.Clone();
        int side = d==North?2:d==South?3:d==East?4:5;
        int opposite=side%2==0?side+1:side-1;
        next[0]=faces[side]; next[1]=faces[opposite]; next[side]=faces[1]; next[opposite]=faces[0];
        return next;
    }
    void Save() => history.Push(new Snapshot { cell=cell, faces=(Face[])faces.Clone(), rotation=rotation, tiles=tiles.Select(t=>t.Copy()).ToList(), health=health, moves=moves });
    void Undo()
    {
        if(history.Count==0){Say("Пока нечего отменять.");return;}
        var old=history.Pop(); cell=old.cell; faces=old.faces; rotation=old.rotation; tiles=old.tiles; health=old.health; moves=old.moves;
        DrawRoom(); DrawPlayer(); Say("Действие отменено."); Tone(330,.12f);
    }
    IEnumerator Roll(Vector2Int d)
    {
        var target=cell+d;
        if(Blocked(target))
        {
            Say(target==Current.exit?"Для выхода активируй все жёлтые руны."
                :Has(Kind.Gate,target)?"Ворота откроются, если поставить ящик на фиолетовую плиту."
                :Has(Kind.RuneGate,target)?"Активируй связанную жёлтую руну, чтобы открыть следующий зал."
                :"Путь перекрыт.");
            Tone(140,.07f); yield break;
        }
        Save(); moving=true; var start=player.position; var end=At(target,.5f);
        var axis=Vector3.Cross(Vector3.up,new Vector3(d.x,0,d.y));
        var from=rotation; var to=Quaternion.AngleAxis(90,axis)*from;
        var pivot=start+new Vector3(d.x*.5f,-.5f,d.y*.5f);
        for(float t=0;t<1;t+=Time.deltaTime/.24f)
        {
            var angle=90*Mathf.SmoothStep(0,1,t);
            player.position=pivot+Quaternion.AngleAxis(angle,axis)*(start-pivot);
            cube.rotation=Quaternion.AngleAxis(angle,axis)*from;
            yield return null;
        }
        cell=target; faces=Rolled(d); rotation=to; player.position=end; cube.rotation=rotation; moves++;
        moving=false; if(aura)aura.GetComponent<Renderer>().sharedMaterial=Mat(FaceColors[(int)Active]); Tone(195+(int)Active*30,.07f);
        if(PitAt(cell)) { Fail("Кубик упал в пропасть!"); yield break; }
        if(Has(Kind.Spike,cell))
        {
            if(Active==Face.Shield) { Say("Щит защитил тебя!"); Tone(560,.16f); Burst(At(cell,.5f),FaceColors[(int)Face.Shield],12); }
            else { health--; Say("Ай! Нужен синий щит."); Tone(105,.2f); if(health<=0){Fail("Попробуй ещё раз!");yield break;} }
        }
        if(cell==Current.exit && Complete())
        {
            Tone(740,.2f);
            if(levelIndex==levels.Count-1){StartCoroutine(Finale());}
            else LoadLevel(levelIndex+1,health);
        }
    }
    IEnumerator Finale()
    {
        moving=true; Say("Древняя дверь открылась!",4f);
        var start=player.position; var startRotation=cube.rotation;
        var background=cam.backgroundColor;
        Burst(start,FaceColors[(int)Face.Gear],24);
        for(float t=0;t<1;t+=Time.deltaTime/1.6f)
        {
            player.position=start+Vector3.up*Mathf.Abs(Mathf.Sin(t*Mathf.PI*2))*.65f;
            cube.rotation=Quaternion.AngleAxis(t*360,Vector3.up)*startRotation;
            cam.backgroundColor=Color.Lerp(background,new Color(.42f,.64f,.69f),t);
            yield return null;
        }
        player.position=start; cube.rotation=startRotation; moving=false; state=ScreenState.Won;
        Tone(880,.3f);
    }
    void Fail(string message) { deaths++; LoadLevel(levelIndex,entryHealth); Say(message+" Уровень начат заново.",3); }
    void Use()
    {
        Tile target=null;
        if(Active==Face.Hammer) target=tiles.FirstOrDefault(t=>t.kind==Kind.Fragile&&!t.done&&(t.cell-cell).sqrMagnitude==1);
        else if(Active==Face.Magnet)
        {
            target=tiles.FirstOrDefault(t=>t.kind==Kind.Box && (t.cell-cell).sqrMagnitude==4 && !Blocked(t.cell-(t.cell-cell)/2) && !PitAt(t.cell-(t.cell-cell)/2));
            if(target!=null)
            {
                Save(); target.cell-=(target.cell-cell)/2;
                bool opened=ActivateMagneticPlates();
                DrawRoom(); Burst(At(target.cell,.5f),FaceColors[(int)Face.Magnet],14);
                Say(opened?"Ящик на плите. Ворота открыты!":"Ящик притянут!");
                Tone(opened?650:440,.18f);return;
            }
        }
        else if(Active==Face.Gear) target=tiles.FirstOrDefault(t=>t.kind==Kind.Rune&&!t.done&&t.cell==cell);
        else if(Active==Face.Bridge) target=tiles.FirstOrDefault(t=>t.kind==Kind.Anchor&&!t.done&&t.cell==cell);
        else if(Active==Face.Heart) target=tiles.FirstOrDefault(t=>t.kind==Kind.Heal&&!t.done&&t.cell==cell&&health<3);
        if(target==null){Say(Active==Face.Shield?"Щит срабатывает на шипах автоматически.":"Нет подходящей цели для этой грани.");Tone(120,.07f);return;}
        Save(); target.done=true;
        if(target.kind==Kind.Heal) health=Mathf.Min(3,health+1);
        bool openedRuneGate=false;
        if(target.kind==Kind.Rune && target.channel>=0)
        {
            foreach(var gate in tiles.Where(t=>t.kind==Kind.RuneGate && t.channel==target.channel))
            {
                gate.done=true;
                openedRuneGate=true;
            }
        }
        DrawRoom(); Burst(At(target.cell,.6f),FaceColors[(int)Active],16);
        Say(Active==Face.Hammer?"Стена разрушена!":Active==Face.Bridge?"Мост появился!":Active==Face.Heart?"Здоровье восстановлено!":Complete()?"Все руны активированы. Выход открыт!":openedRuneGate?"Руна активирована. Следующий зал открыт!":"Руна активирована!");
        Tone(470+(int)Active*50,.20f);
    }
    void Burst(Vector3 at,Color color,int count)
    {
        for(int i=0;i<count;i++)
        {
            var angle=i*2.399963f; var direction=new Vector3(Mathf.Cos(angle),.65f+(i%3)*.25f,Mathf.Sin(angle));
            var bit=Shape(i%3==0?PrimitiveType.Cube:PrimitiveType.Sphere,board,at,Vector3.one*(.07f+(i%4)*.025f),color,"Magic spark");
            StartCoroutine(FlySpark(bit.transform,direction));
        }
    }
    IEnumerator FlySpark(Transform bit,Vector3 direction)
    {
        var origin=bit.localPosition; var size=bit.localScale;
        for(float t=0;t<1;t+=Time.deltaTime/.55f)
        {
            if(!bit)yield break;
            bit.localPosition=origin+direction*t*.9f+Vector3.down*t*t*.4f;
            bit.localScale=size*(1-t);bit.Rotate(90*Time.deltaTime,130*Time.deltaTime,0);
            yield return null;
        }
        if(bit)Destroy(bit.gameObject);
    }
    void Say(string s,float seconds=2.2f){notice=s;noticeUntil=Time.unscaledTime+seconds;}
    void Tone(float frequency,float duration)
    {
        if(!audioSource)return; int rate=22050,n=Mathf.RoundToInt(rate*duration); var samples=new float[n];
        for(int i=0;i<n;i++) samples[i]=Mathf.Sin(2*Mathf.PI*frequency*i/rate)*Mathf.Sin(Mathf.PI*i/n)*.16f;
        var clip=AudioClip.Create("Chime",n,1,rate,false); clip.SetData(samples,0); audioSource.PlayOneShot(clip); Destroy(clip,duration+1);
    }
    void Update()
    {
        if(state==ScreenState.Menu||state==ScreenState.Won)return;
        if(Input.GetKeyDown(KeyCode.Escape)&&!moving){state=state==ScreenState.Playing?ScreenState.Paused:ScreenState.Playing;return;}
        if(state!=ScreenState.Playing)return;
        elapsed+=Time.deltaTime;
        if(Input.GetKeyDown(KeyCode.Tab)) overview=!overview;
        if(moving)return;
        if(Input.GetKeyDown(KeyCode.R)){LoadLevel(levelIndex,entryHealth);return;}
        if(Input.GetKeyDown(KeyCode.Z)){Undo();return;}
        if(Input.GetKeyDown(KeyCode.E)){Use();return;}
        if(Input.GetKeyDown(KeyCode.W)||Input.GetKeyDown(KeyCode.UpArrow))StartCoroutine(Roll(North));
        else if(Input.GetKeyDown(KeyCode.S)||Input.GetKeyDown(KeyCode.DownArrow))StartCoroutine(Roll(South));
        else if(Input.GetKeyDown(KeyCode.D)||Input.GetKeyDown(KeyCode.RightArrow))StartCoroutine(Roll(East));
        else if(Input.GetKeyDown(KeyCode.A)||Input.GetKeyDown(KeyCode.LeftArrow))StartCoroutine(Roll(West));
    }

    void InitGui()
    {
        if(titleStyle!=null)return;
        titleStyle=new GUIStyle(GUI.skin.label){font=uiFont,fontSize=34,fontStyle=FontStyle.Bold,alignment=TextAnchor.MiddleCenter,normal={textColor=Cream}};
        bodyStyle=new GUIStyle(GUI.skin.label){font=uiFont,fontSize=20,wordWrap=true,normal={textColor=Cream}};
        smallStyle=new GUIStyle(bodyStyle){fontSize=15};
        buttonStyle=new GUIStyle(GUI.skin.button){font=uiFont,fontSize=22,fontStyle=FontStyle.Bold};
    }
    void Box(Rect r,Color color){var old=GUI.color;GUI.color=color;GUI.DrawTexture(r,Texture2D.whiteTexture);GUI.color=old;}
    void FaceBadge(float x,float y,float width,Face f,string label)
    {
        Box(new Rect(x,y,width,46),FaceColors[(int)f]);
        var style=new GUIStyle(smallStyle){alignment=TextAnchor.MiddleCenter,normal={textColor=Ink},fontStyle=FontStyle.Bold};
        GUI.Label(new Rect(x,y,width,46),label,style);
    }
    void OnGUI()
    {
        InitGui(); float scale=Mathf.Min(Screen.width/1280f,Screen.height/720f);
        GUI.matrix=Matrix4x4.TRS(new Vector3((Screen.width-1280*scale)/2,(Screen.height-720*scale)/2,0),Quaternion.identity,Vector3.one*scale);
        if(state==ScreenState.Playing||state==ScreenState.Paused)
        {
            Box(new Rect(18,18,390,116),new Color(.10f,.085f,.21f,.94f));
            GUI.Label(new Rect(32,23,360,29),$"Уровень {levelIndex+1} / {levels.Count}",bodyStyle);
            GUI.Label(new Rect(32,56,360,27),"Здоровье: "+new string('♥',health)+new string('♡',3-health),bodyStyle);
            int runeCount=tiles.Count(t=>t.kind==Kind.Rune);
            string difficulty=levelIndex==0?"Легко":levelIndex==1?"Средне":levelIndex==2?"Сложно":"Хардкор";
            GUI.Label(new Rect(32,87,360,32),$"Руны: {runeCount-Remaining()}/{runeCount}    Ходы: {moves}    {difficulty}",smallStyle);
            Box(new Rect(550,18,180,67),new Color(.10f,.085f,.21f,.94f));
            GUI.Label(new Rect(568,21,144,24),"ВРЕМЯ",smallStyle);
            GUI.Label(new Rect(568,45,144,33),$"{Mathf.FloorToInt(elapsed/60):00}:{Mathf.FloorToInt(elapsed%60):00}",bodyStyle);
            Box(new Rect(953,18,309,178),new Color(.10f,.085f,.21f,.94f));
            GUI.Label(new Rect(969,25,280,27),"АКТИВНАЯ ГРАНЬ",smallStyle);
            FaceBadge(969,52,277,Active,FaceNames[(int)Active]);
            FaceBadge(969,103,135,Rolled(North)[0],"W"); FaceBadge(1110,103,136,Rolled(South)[0],"S");
            FaceBadge(969,151,135,Rolled(West)[0],"A"); FaceBadge(1110,151,136,Rolled(East)[0],"D");
            Box(new Rect(18,622,1244,80),new Color(.10f,.085f,.21f,.94f));
            GUI.Label(new Rect(36,629,1200,31),Time.unscaledTime<noticeUntil?notice:Current.hint,bodyStyle);
            GUI.Label(new Rect(36,667,1200,26),"WASD — перекат    E — способности    Z — отмена    R — заново    Tab — обзор комнаты    Esc — пауза",smallStyle);
        }
        if(state==ScreenState.Menu||state==ScreenState.Paused||state==ScreenState.Won)
        {
            Box(new Rect(0,0,1280,720),new Color(.045f,.035f,.10f,.69f));
            Box(new Rect(365,134,550,450),new Color(.15f,.11f,.28f,.98f));
            if(state==ScreenState.Menu)
            {
                GUI.Label(new Rect(385,167,510,70),"DICE DUNGEON",titleStyle);
                GUI.Label(new Rect(405,242,470,72),"Шесть цветных граней магического куба.\nНайди выход из сказочного подземелья!",bodyStyle);
                if(GUI.Button(new Rect(455,340,370,60),"ИГРАТЬ",buttonStyle)){moves=deaths=0;elapsed=0;LoadLevel(0,3);state=ScreenState.Playing;}
                if(GUI.Button(new Rect(455,417,370,55),"ВЫХОД",buttonStyle))Application.Quit();
                GUI.Label(new Rect(405,502,470,65),"WASD — движение  •  E — магия  •  Z — отмена",smallStyle);
            }
            else if(state==ScreenState.Paused)
            {
                GUI.Label(new Rect(385,170,510,70),"ПАУЗА",titleStyle);
                if(GUI.Button(new Rect(455,275,370,58),"ПРОДОЛЖИТЬ",buttonStyle))state=ScreenState.Playing;
                if(GUI.Button(new Rect(455,350,370,58),"НАЧАТЬ КОМНАТУ ЗАНОВО",buttonStyle)){LoadLevel(levelIndex,entryHealth);state=ScreenState.Playing;}
                if(GUI.Button(new Rect(455,425,370,58),"ГЛАВНОЕ МЕНЮ",buttonStyle))state=ScreenState.Menu;
            }
            else
            {
                GUI.Label(new Rect(385,168,510,85),"КУБИК НА СВОБОДЕ!",titleStyle);
                GUI.Label(new Rect(425,260,440,110),$"Все 6 комнат пройдены!\nВремя: {Mathf.FloorToInt(elapsed/60):00}:{Mathf.FloorToInt(elapsed%60):00}\nХоды: {moves}   Падения: {deaths}",bodyStyle);
                if(GUI.Button(new Rect(455,406,370,60),"ИГРАТЬ СНОВА",buttonStyle)){moves=deaths=0;elapsed=0;LoadLevel(0,3);state=ScreenState.Playing;}
                if(GUI.Button(new Rect(455,481,370,55),"ГЛАВНОЕ МЕНЮ",buttonStyle))state=ScreenState.Menu;
            }
        }
    }
}





