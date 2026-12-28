// Cliente de mods para R.E.P.O.: instala la lista compartida, la mantiene al dia y abre el juego con mods.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Cliente de mods R.E.P.O.")]
[assembly: AssemblyVersion("1.0.1.0")]

public class Aviso : Exception { public Aviso(string m) : base(m) { } }

public class Mod
{
    public string Id, Version, Url, Sha256, Contenido;
    public string Archivo { get { return Id + "-" + Version + "-" + Sha256.Substring(0, 8) + ".zip"; } }
}

public class Lista
{
    public List<Mod> Mods = new List<Mod>();
    public string ClienteVersion = "", ClienteUrl = "", ClienteSha256 = "";

    static string S(IDictionary d, string k) { return d.Contains(k) && d[k] != null ? d[k].ToString() : ""; }

    public static Lista Leer(string json)
    {
        var r = new JavaScriptSerializer().DeserializeObject(json) as IDictionary;
        if (r == null || !r.Contains("mods")) throw new Aviso("La lista de mods está dañada.");
        var l = new Lista();
        foreach (var o in (IEnumerable)r["mods"])
        {
            var d = (IDictionary)o;
            var m = new Mod { Id = S(d, "id"), Version = S(d, "version"), Url = S(d, "url"), Sha256 = S(d, "sha256").ToLowerInvariant(), Contenido = S(d, "contenido") };
            if (!Regex.IsMatch(m.Id, @"^[\w-]+$") || !Regex.IsMatch(m.Version, @"^\d+\.\d+\.\d+$") || !Regex.IsMatch(m.Sha256, "^[0-9a-f]{64}$") || !Nucleo.UrlPermitida(m.Url))
                throw new Aviso("La lista de mods tiene una entrada no válida: " + m.Id);
            l.Mods.Add(m);
        }
        var c = r.Contains("cliente") ? r["cliente"] as IDictionary : null;
        if (c != null)
        {
            l.ClienteVersion = S(c, "version"); l.ClienteUrl = S(c, "url"); l.ClienteSha256 = S(c, "sha256").ToLowerInvariant();
            if (l.ClienteUrl != "" && !Nucleo.UrlPermitida(l.ClienteUrl)) throw new Aviso("La dirección del cliente no es válida.");
        }
        return l;
    }

    public string Escribir()
    {
        var js = new JavaScriptSerializer();
        var sb = new StringBuilder("{\n  \"cliente\": { \"version\": " + js.Serialize(ClienteVersion) + ", \"url\": " + js.Serialize(ClienteUrl) + ", \"sha256\": " + js.Serialize(ClienteSha256) + " },\n  \"mods\": [\n");
        sb.Append(string.Join(",\n", Mods.Select(m => "    { \"id\": " + js.Serialize(m.Id) + ", \"version\": " + js.Serialize(m.Version) + ", \"url\": " + js.Serialize(m.Url)
            + ", \"sha256\": " + js.Serialize(m.Sha256) + (m.Contenido == "" || m.Contenido == null ? "" : ", \"contenido\": " + js.Serialize(m.Contenido)) + " }").ToArray()));
        return sb.Append("\n  ]\n}\n").ToString();
    }
}

public static class Nucleo
{
    public const string Repo = "juanstebang025/repo-mods";
    public const string Crudo = "https://raw.githubusercontent.com/" + Repo + "/main/";
    const string AppId = "3241660", Cargador = "BepInEx-BepInExPack";
    public static readonly string Base = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "ClienteREPO");
    public static string Perfil { get { return Path.Combine(Base, "perfil"); } }
    static string Cache { get { return Path.Combine(Base, "descargas"); } }
    static string ListaLocal { get { return Path.Combine(Base, "mods.json"); } }
    static string Marca { get { return Path.Combine(Perfil, "instalado.txt"); } }
    public static string PerfilThunderstore
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Thunderstore Mod Manager\DataFolder\REPO\profiles\Default"); }
    }
    // El anfitrion juega con su perfil de Thunderstore y es quien comparte la lista.
    public static bool EsAnfitrion { get { return File.Exists(Path.Combine(Base, "anfitrion.txt")); } }
    public static Action<string, int> Informar = (t, p) => { };

    public static bool UrlPermitida(string u)
    {
        return u.StartsWith("https://thunderstore.io/package/download/", StringComparison.Ordinal) || u.StartsWith(Crudo, StringComparison.Ordinal);
    }

    public static string Sha(byte[] b) { using (var s = SHA256.Create()) return BitConverter.ToString(s.ComputeHash(b)).Replace("-", "").ToLowerInvariant(); }

    public static byte[] Bajar(string url, Action<int> avance)
    {
        var q = (HttpWebRequest)WebRequest.Create(url);
        q.UserAgent = "ClienteREPO/1.0"; q.Timeout = 20000; q.ReadWriteTimeout = 30000;
        q.CachePolicy = new System.Net.Cache.RequestCachePolicy(System.Net.Cache.RequestCacheLevel.NoCacheNoStore);
        using (var r = q.GetResponse()) using (var s = r.GetResponseStream()) using (var m = new MemoryStream())
        {
            var b = new byte[65536]; int n; long total = r.ContentLength;
            while ((n = s.Read(b, 0, b.Length)) > 0)
            {
                m.Write(b, 0, n);
                if (m.Length > 300L * 1024 * 1024) throw new Aviso("La descarga es demasiado grande.");
                if (avance != null && total > 0) avance((int)(m.Length * 100 / total));
            }
            return m.ToArray();
        }
    }

    public static Lista ObtenerLista(out bool sinInternet)
    {
        sinInternet = false;
        Directory.CreateDirectory(Base);
        string prueba = Environment.GetEnvironmentVariable("CLIENTE_REPO_LISTA");
        if (!string.IsNullOrEmpty(prueba)) return Lista.Leer(File.ReadAllText(prueba));
        try
        {
            string t = Encoding.UTF8.GetString(Bajar(Crudo + "mods.json", null));
            var l = Lista.Leer(t);
            File.WriteAllText(ListaLocal, t);
            return l;
        }
        catch (WebException)
        {
            if (!File.Exists(ListaLocal)) throw new Aviso("No puedo descargar la lista de mods. Revisa tu conexión e inténtalo otra vez.");
            sinInternet = true;
            return Lista.Leer(File.ReadAllText(ListaLocal));
        }
    }

    static byte[] Paquete(Mod m, int i, int total)
    {
        Directory.CreateDirectory(Cache);
        string f = Path.Combine(Cache, m.Archivo);
        if (File.Exists(f)) { var c = File.ReadAllBytes(f); if (Sha(c) == m.Sha256) return c; }
        var b = Bajar(m.Url, p => Informar("Descargando " + Nombre(m.Id) + "...", (i * 100 + p) / total));
        if (Sha(b) != m.Sha256) throw new Aviso("La descarga de " + Nombre(m.Id) + " no coincide con la de la lista. No la instalo.");
        File.WriteAllBytes(f + ".tmp", b);
        File.Delete(f); File.Move(f + ".tmp", f);
        return b;
    }

    public static string Nombre(string id) { int i = id.LastIndexOf('-'); return i < 0 ? id : id.Substring(i + 1); }
    static string Firma(Lista l) { return string.Join("\n", l.Mods.Select(m => m.Id + " " + m.Version + " " + m.Sha256).ToArray()); }

    public static bool AlDia(Lista l)
    {
        if (!File.Exists(Marca) || !File.Exists(Path.Combine(Perfil, @"BepInEx\core\BepInEx.Preloader.dll"))) return false;
        string[] t = File.ReadAllText(Marca).Split(new[] { "\n--\n" }, StringSplitOptions.None);
        if (t.Length != 2 || t[0] != Firma(l)) return false;
        return t[1].Split('\n').All(x => x == "" || File.Exists(Path.Combine(Perfil, x)));
    }

    // Reconstruye el perfil entero en una carpeta aparte y luego lo cambia de golpe. Conserva la configuracion.
    public static void Instalar(Lista l)
    {
        if (JuegoAbierto()) throw new Aviso("Cierra R.E.P.O. antes de actualizar los mods.");
        if (!l.Mods.Any(m => m.Id == Cargador)) throw new Aviso("A la lista le falta BepInExPack.");
        string nuevo = Path.Combine(Base, "perfil_nuevo"), viejo = Path.Combine(Base, "perfil_viejo");
        Borrar(nuevo); Borrar(viejo);
        Directory.CreateDirectory(nuevo);
        for (int i = 0; i < l.Mods.Count; i++)
        {
            var m = l.Mods[i];
            Informar("Preparando " + Nombre(m.Id) + "...", i * 100 / l.Mods.Count);
            Extraer(Paquete(m, i, l.Mods.Count), m.Id, nuevo);
        }
        if (!File.Exists(Path.Combine(nuevo, @"BepInEx\core\BepInEx.Preloader.dll"))) throw new Aviso("BepInEx no se ha instalado bien.");
        string cfg = Path.Combine(Perfil, @"BepInEx\config");
        if (Directory.Exists(cfg)) Copiar(cfg, Path.Combine(nuevo, @"BepInEx\config"));
        var dlls = Directory.GetFiles(nuevo, "*.dll", SearchOption.AllDirectories).Select(f => f.Substring(nuevo.Length + 1)).ToArray();
        File.WriteAllText(Path.Combine(nuevo, "instalado.txt"), Firma(l) + "\n--\n" + string.Join("\n", dlls));
        if (Directory.Exists(Perfil)) Directory.Move(Perfil, viejo);
        try { Directory.Move(nuevo, Perfil); }
        catch { if (Directory.Exists(viejo) && !Directory.Exists(Perfil)) Directory.Move(viejo, Perfil); throw; }
        try { Borrar(viejo); } catch (IOException) { }
        foreach (var f in Directory.GetFiles(Cache)) if (!l.Mods.Any(m => m.Archivo == Path.GetFileName(f))) try { File.Delete(f); } catch (IOException) { }
        Informar("Mods al día.", 100);
    }

    static void Extraer(byte[] zip, string id, string raiz)
    {
        using (var z = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read))
            foreach (var e in z.Entries)
            {
                string n = e.FullName.Replace('\\', '/');
                if (n.EndsWith("/")) continue;
                string d = Destino(n, id);
                if (d == null) continue;
                string f = Path.GetFullPath(Path.Combine(raiz, d));
                if (!f.StartsWith(Path.GetFullPath(raiz) + "\\", StringComparison.OrdinalIgnoreCase)) throw new Aviso("El paquete de " + Nombre(id) + " no es seguro.");
                Directory.CreateDirectory(Path.GetDirectoryName(f));
                using (var s = e.Open()) using (var o = File.Create(f)) s.CopyTo(o);
            }
    }

    // Misma colocacion que usa Thunderstore: cada mod en su carpeta dentro de plugins, patchers...
    static string Destino(string n, string id)
    {
        if (id == Cargador) return n.StartsWith("BepInExPack/", StringComparison.OrdinalIgnoreCase) ? n.Substring(12) : null;
        if (n.StartsWith("BepInEx/", StringComparison.OrdinalIgnoreCase)) n = n.Substring(8);
        int i = n.IndexOf('/');
        string c = i > 0 ? n.Substring(0, i).ToLowerInvariant() : "";
        if (c == "config") return "BepInEx/config/" + n.Substring(i + 1);
        if (c == "plugins" || c == "patchers" || c == "monomod" || c == "core") return "BepInEx/" + c + "/" + id + "/" + n.Substring(i + 1);
        return "BepInEx/plugins/" + id + "/" + n;
    }

    static void Borrar(string d) { if (Directory.Exists(d)) Directory.Delete(d, true); }

    static void Copiar(string de, string a)
    {
        foreach (var f in Directory.GetFiles(de, "*", SearchOption.AllDirectories))
        {
            string t = Path.Combine(a, f.Substring(de.Length + 1));
            Directory.CreateDirectory(Path.GetDirectoryName(t));
            File.Copy(f, t, true);
        }
    }

    public static bool JuegoAbierto() { return Process.GetProcessesByName("REPO").Length > 0; }

    static string Steam()
    {
        var s = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        if (s == null || !File.Exists(Path.Combine(s, "steam.exe"))) throw new Aviso("No encuentro Steam en este PC.");
        return Path.GetFullPath(s);
    }

    public static string CarpetaJuego()
    {
        string s = Steam();
        var libs = new List<string> { s };
        string v = Path.Combine(s, @"steamapps\libraryfolders.vdf");
        if (File.Exists(v)) foreach (Match m in Regex.Matches(File.ReadAllText(v), "\"path\"\\s+\"([^\"]+)\"")) libs.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
        foreach (var l in libs)
        {
            string a = Path.Combine(l, @"steamapps\appmanifest_" + AppId + ".acf");
            if (!File.Exists(a)) continue;
            string g = Path.Combine(l, @"steamapps\common", Regex.Match(File.ReadAllText(a), "\"installdir\"\\s+\"([^\"]+)\"").Groups[1].Value);
            if (File.Exists(Path.Combine(g, "REPO.exe"))) return g;
        }
        throw new Aviso("No encuentro R.E.P.O. Instálalo desde Steam.");
    }

    // Abre el juego con mods. Devuelve el registro donde BepInEx cuenta que ha cargado.
    public static string Jugar(string perfil)
    {
        if (JuegoAbierto()) throw new Aviso("R.E.P.O. ya está abierto.");
        string g = CarpetaJuego(), pre = Path.Combine(perfil, @"BepInEx\core\BepInEx.Preloader.dll");
        if (!File.Exists(pre)) throw new Aviso("Falta BepInEx. Pulsa Reparar.");
        string ver = Path.Combine(g, ".doorstop_version");
        if (!File.Exists(Path.Combine(g, "winhttp.dll")) || !File.Exists(ver) || !File.ReadAllText(ver).StartsWith("4"))
        {
            File.Copy(Path.Combine(perfil, "winhttp.dll"), Path.Combine(g, "winhttp.dll"), true);
            File.Copy(Path.Combine(perfil, ".doorstop_version"), ver, true);
            // Apagado por defecto: abrir desde Steam sigue siendo jugar sin mods.
            string ini = File.ReadAllText(Path.Combine(perfil, "doorstop_config.ini"));
            File.WriteAllText(Path.Combine(g, "doorstop_config.ini"), Regex.Replace(ini, @"(?m)^enabled\s*=\s*true", "enabled = false"));
        }
        string log = Path.Combine(perfil, @"BepInEx\LogOutput.log");
        try { File.Delete(log); } catch (IOException) { }
        Process.Start(new ProcessStartInfo(Path.Combine(Steam(), "steam.exe"),
            "-applaunch " + AppId + " --doorstop-enabled true --doorstop-target-assembly \"" + pre + "\"") { UseShellExecute = false });
        return log;
    }

    public static string EsperarCarga(string log, int segundos)
    {
        var fin = DateTime.UtcNow.AddSeconds(segundos);
        while (DateTime.UtcNow < fin)
        {
            Thread.Sleep(1000);
            if (!File.Exists(log)) continue;
            string t;
            try { using (var f = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(f)) t = r.ReadToEnd(); }
            catch (IOException) { continue; }
            if (!t.Contains("Chainloader startup complete")) continue;
            int n = Regex.Matches(t, @"(?m)^\[Info\s*:\s*BepInEx\] Loading \[").Count;
            var mal = Regex.Matches(t, @"(?m)^\[(?:Error|Fatal)\s*:\s*BepInEx\] (.+)$").Cast<Match>().Select(m => m.Groups[1].Value.Trim()).ToArray();
            return mal.Length == 0 ? "Juego abierto con " + n + " mods cargados." : "Se han cargado " + n + " mods, pero hay un fallo: " + mal[0];
        }
        return "El juego no ha confirmado los mods. Si se ha abierto sin ellos, ciérralo y pulsa Reparar.";
    }

    public static bool ActualizarCliente(Lista l)
    {
        Version nueva;
        if (!Version.TryParse(l.ClienteVersion, out nueva) || nueva <= new Version(Assembly.GetExecutingAssembly().GetName().Version.ToString(3))) return false;
        Informar("Actualizando el cliente...", 0);
        var b = Bajar(l.ClienteUrl, p => Informar("Actualizando el cliente...", p));
        if (Sha(b) != l.ClienteSha256) throw new Aviso("La actualización del cliente no coincide con la de la lista. No la instalo.");
        string yo = Application.ExecutablePath;
        File.WriteAllBytes(yo + ".nuevo", b);
        if (File.Exists(yo + ".viejo")) File.Delete(yo + ".viejo");
        File.Move(yo, yo + ".viejo");
        try { File.Move(yo + ".nuevo", yo); } catch { File.Move(yo + ".viejo", yo); throw; }
        // Si Windows bloquea la version nueva, se vuelve a la que ya funcionaba.
        try { Process.Start(yo); return true; }
        catch (System.ComponentModel.Win32Exception) { File.Delete(yo); File.Move(yo + ".viejo", yo); return false; }
    }

    // ---- Anfitrion ----

    public static List<Mod> LeerThunderstore()
    {
        string y = Path.Combine(PerfilThunderstore, "mods.yml");
        if (!File.Exists(y)) throw new Aviso("No encuentro tu perfil Default de Thunderstore.");
        var r = new List<Mod>();
        foreach (var b in Regex.Split(File.ReadAllText(y), @"(?m)^- "))
        {
            string id = Regex.Match(b, @"(?m)^  name: (\S+)").Groups[1].Value;
            if (id == "" || !Regex.IsMatch(b, @"(?m)^  enabled: true")) continue;
            var v = Regex.Match(b, @"major: (\d+)\s+minor: (\d+)\s+patch: (\d+)");
            r.Add(new Mod { Id = id, Version = v.Groups[1].Value + "." + v.Groups[2].Value + "." + v.Groups[3].Value });
        }
        return r;
    }

    static string Local(string id) { return Path.Combine(PerfilThunderstore, @"BepInEx\plugins\" + id); }
    static bool EsLocal(string id) { return id.StartsWith("Unknown-", StringComparison.Ordinal); }

    static string HuellaCarpeta(string d)
    {
        var sb = new StringBuilder();
        foreach (var f in Archivos(d)) sb.Append(f.Substring(d.Length + 1).ToLowerInvariant()).Append(' ').Append(Sha(File.ReadAllBytes(f))).Append('\n');
        return Sha(Encoding.UTF8.GetBytes(sb.ToString()));
    }

    static IEnumerable<string> Archivos(string d)
    {
        return Directory.GetFiles(d, "*", SearchOption.AllDirectories).Where(f => Path.GetFileName(f) != "mm_v2_manifest.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase);
    }

    public static List<string> Cambios(Lista publicada)
    {
        var r = new List<string>();
        var mios = LeerThunderstore();
        foreach (var m in mios)
        {
            var p = publicada.Mods.FirstOrDefault(x => x.Id == m.Id);
            if (p == null) r.Add("+ " + Nombre(m.Id) + " " + m.Version);
            else if (p.Version != m.Version) r.Add("~ " + Nombre(m.Id) + " " + p.Version + " > " + m.Version);
            else if (EsLocal(m.Id) && p.Contenido != HuellaCarpeta(Local(m.Id))) r.Add("~ " + Nombre(m.Id) + " " + m.Version + " (modificado)");
        }
        foreach (var p in publicada.Mods) if (!mios.Any(m => m.Id == p.Id)) r.Add("- " + Nombre(p.Id));
        return r;
    }

    // Deja en 'salida' todo lo que hay que subir: mods.json y los paquetes de los mods propios.
    public static Lista Preparar(Lista antes, string salida)
    {
        Directory.CreateDirectory(Path.Combine(salida, "mods")); Directory.CreateDirectory(Cache);
        var l = new Lista { ClienteVersion = antes.ClienteVersion, ClienteUrl = antes.ClienteUrl, ClienteSha256 = antes.ClienteSha256 };
        var mios = LeerThunderstore();
        for (int i = 0; i < mios.Count; i++)
        {
            var m = mios[i];
            Informar("Preparando " + Nombre(m.Id) + "...", i * 100 / mios.Count);
            var p = antes.Mods.FirstOrDefault(x => x.Id == m.Id && x.Version == m.Version);
            if (EsLocal(m.Id))
            {
                m.Contenido = HuellaCarpeta(Local(m.Id));
                if (p != null && p.Contenido == m.Contenido) { l.Mods.Add(p); continue; }
                byte[] z;
                using (var ms = new MemoryStream())
                {
                    using (var a = new ZipArchive(ms, ZipArchiveMode.Create, true))
                        foreach (var f in Archivos(Local(m.Id)))
                            using (var o = a.CreateEntry(f.Substring(Local(m.Id).Length + 1).Replace('\\', '/')).Open()) { var b = File.ReadAllBytes(f); o.Write(b, 0, b.Length); }
                    z = ms.ToArray();
                }
                m.Sha256 = Sha(z); m.Url = Crudo + "mods/" + m.Archivo;
                File.WriteAllBytes(Path.Combine(salida, "mods", m.Archivo), z);
                File.WriteAllBytes(Path.Combine(Cache, m.Archivo), z);
            }
            else
            {
                if (p != null) { l.Mods.Add(p); continue; }
                string autor = m.Id.Substring(0, m.Id.LastIndexOf('-'));
                m.Url = "https://thunderstore.io/package/download/" + autor + "/" + Nombre(m.Id) + "/" + m.Version + "/";
                var z = Bajar(m.Url, null);
                m.Sha256 = Sha(z);
                File.WriteAllBytes(Path.Combine(Cache, m.Archivo), z);
            }
            l.Mods.Add(m);
        }
        string exe = Path.Combine(salida, "ClienteREPO.exe");
        if (File.Exists(exe))
        {
            l.ClienteVersion = AssemblyName.GetAssemblyName(exe).Version.ToString(3);
            l.ClienteSha256 = Sha(File.ReadAllBytes(exe)); l.ClienteUrl = Crudo + "ClienteREPO.exe";
        }
        File.WriteAllText(Path.Combine(salida, "mods.json"), l.Escribir());
        return l;
    }

    static string Gh(string args, string entrada, bool puedeFallar)
    {
        var i = new ProcessStartInfo("gh", args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using (var p = Process.Start(i))
        {
            var err = new StringBuilder();
            p.ErrorDataReceived += (s, e) => { if (e.Data != null) err.AppendLine(e.Data); };
            p.BeginErrorReadLine();
            if (entrada != null) p.StandardInput.Write(entrada);
            p.StandardInput.Close();
            string o = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode == 0) return o.Trim();
            if (puedeFallar && err.ToString().Contains("404")) return "";
            throw new Aviso("GitHub no ha aceptado el cambio: " + err.ToString().Trim());
        }
    }

    // Sube primero los paquetes y al final mods.json: nadie ve una lista que apunte a algo que aun no esta.
    public static void Publicar(string salida)
    {
        string quien = Gh("api user --jq \"(.id|tostring) + \\\"+\\\" + .login\"", null, false);
        var js = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
        var fs = Directory.GetFiles(Path.Combine(salida, "mods")).Concat(new[] { Path.Combine(salida, "mods.json") }).ToArray();
        for (int i = 0; i < fs.Length; i++)
        {
            string ruta = fs[i].Substring(salida.Length + 1).Replace('\\', '/');
            Informar("Subiendo " + Path.GetFileName(ruta) + "...", i * 100 / fs.Length);
            string sha = Gh("api repos/" + Repo + "/contents/" + ruta + " --jq .sha", null, true);
            // Correo de GitHub que no revela el personal.
            var autor = new Dictionary<string, object> { { "name", "ClienteREPO" }, { "email", quien + "@users.noreply.github.com" } };
            var d = new Dictionary<string, object> { { "message", "Actualizar " + ruta }, { "content", Convert.ToBase64String(File.ReadAllBytes(fs[i])) }, { "author", autor }, { "committer", autor } };
            if (sha != "") d["sha"] = sha;
            Gh("api -X PUT repos/" + Repo + "/contents/" + ruta + " --input - --jq .commit.sha", js.Serialize(d), false);
        }
        Informar("Compartido.", 100);
    }
}

public class Ventana : Form
{
    static readonly Color Fondo = Color.FromArgb(22, 22, 26), Panel2 = Color.FromArgb(34, 34, 40), Texto = Color.FromArgb(236, 236, 240), Suave = Color.FromArgb(160, 160, 172), Acento = Color.FromArgb(255, 196, 0);
    readonly Button jugar = new Button(), reparar = new Button(), compartir = new Button();
    readonly Label estado = new Label();
    readonly ProgressBar barra = new ProgressBar();
    readonly ListBox mods = new ListBox();
    Lista lista;
    bool ocupado;

    public Ventana()
    {
        Text = "Mods de R.E.P.O."; ClientSize = new Size(440, 470); FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen; BackColor = Fondo; ForeColor = Texto; Font = new Font("Segoe UI", 10f); AutoScaleMode = AutoScaleMode.Dpi;
        Controls.Add(new Label { Text = "Mods de R.E.P.O.", Font = new Font("Segoe UI Semibold", 18f), AutoSize = true, Location = new Point(20, 16) });
        mods.SetBounds(24, 64, 392, 190); mods.BackColor = Panel2; mods.ForeColor = Texto; mods.BorderStyle = BorderStyle.None; mods.SelectionMode = SelectionMode.None; mods.IntegralHeight = false; mods.AccessibleName = "Mods de la partida";
        estado.SetBounds(24, 264, 392, 44); estado.ForeColor = Suave;
        barra.SetBounds(24, 312, 392, 8);
        Boton(jugar, "JUGAR", 24, 332, 392, 60); jugar.BackColor = Acento; jugar.ForeColor = Color.Black; jugar.Font = new Font("Segoe UI Semibold", 16f);
        Boton(reparar, "Reparar", 24, 406, Nucleo.EsAnfitrion ? 190 : 392, 40);
        Boton(compartir, "Compartir mis mods", 226, 406, 190, 40); compartir.Visible = Nucleo.EsAnfitrion;
        Controls.AddRange(new Control[] { mods, estado, barra });
        jugar.Click += (s, e) => Hacer(AlJugar);
        reparar.Click += (s, e) => Hacer(() => { var l = Obtener(); Nucleo.Instalar(l); Decir("Mods reinstalados. Ya puedes jugar.", 100); });
        compartir.Click += (s, e) => Hacer(AlCompartir);
        Nucleo.Informar = Decir;
        Shown += (s, e) => Hacer(AlAbrir);
        FormClosing += (s, e) => { if (ocupado && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; estado.Text = "Espera a que termine, por favor."; } };
    }

    void Boton(Button b, string t, int x, int y, int w, int h)
    {
        b.Text = t; b.SetBounds(x, y, w, h); b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderSize = 0; b.BackColor = Panel2; b.ForeColor = Texto; b.Cursor = Cursors.Hand; Controls.Add(b);
    }

    void Decir(string t, int p) { Ui(() => { estado.Text = t; barra.Value = Math.Max(0, Math.Min(100, p)); }); }
    void Ui(Action a) { if (InvokeRequired) Invoke(a); else a(); }

    void Hacer(Action a)
    {
        if (ocupado) return;
        ocupado = true; jugar.Enabled = reparar.Enabled = compartir.Enabled = false;
        new Thread(() =>
        {
            try { a(); }
            catch (Aviso e) { Decir(e.Message, 0); }
            catch (UnauthorizedAccessException) { Decir("Windows no me deja escribir en una carpeta. Cierra el juego y vuelve a intentarlo.", 0); }
            catch (Exception e) { Decir("Algo ha fallado: " + e.Message, 0); }
            finally { try { Ui(() => { ocupado = false; jugar.Enabled = reparar.Enabled = compartir.Enabled = true; }); } catch (InvalidOperationException) { } }
        }) { IsBackground = true }.Start();
    }

    Lista Obtener()
    {
        Decir("Buscando actualizaciones...", 0);
        bool sin; lista = Nucleo.ObtenerLista(out sin);
        Ui(() => { mods.Items.Clear(); foreach (var m in lista.Mods) mods.Items.Add("  " + Nucleo.Nombre(m.Id) + "   " + m.Version); });
        if (!sin && Nucleo.ActualizarCliente(lista)) { Ui(() => { ocupado = false; Application.Exit(); }); Thread.Sleep(Timeout.Infinite); }
        if (sin) Decir("Sin conexión: uso la última lista.", 0);
        return lista;
    }

    void AlAbrir()
    {
        try { File.Delete(Application.ExecutablePath + ".viejo"); } catch (Exception) { }
        var l = Obtener();
        if (Nucleo.EsAnfitrion)
        {
            var c = Nucleo.Cambios(l);
            Decir(c.Count == 0 ? "Tus amigos tienen los mismos mods que tú." : "Has cambiado " + c.Count + " mod(s) y tus amigos aún no los tienen. Pulsa Compartir.", 100);
        }
        else Decir(Nucleo.AlDia(l) ? "Todo al día. Pulsa Jugar." : "Hay mods nuevos. Se instalan al pulsar Jugar.", 100);
    }

    void AlJugar()
    {
        string perfil = Nucleo.PerfilThunderstore;
        if (!Nucleo.EsAnfitrion) { var l = Obtener(); if (!Nucleo.AlDia(l)) Nucleo.Instalar(l); perfil = Nucleo.Perfil; }
        Decir("Abriendo R.E.P.O. con mods...", 100);
        Decir(Nucleo.EsperarCarga(Nucleo.Jugar(perfil), 120), 100);
    }

    void AlCompartir()
    {
        var l = Obtener();
        var c = Nucleo.Cambios(l);
        if (c.Count == 0) { Decir("No hay cambios: tus amigos ya tienen tus mods.", 100); return; }
        var r = DialogResult.No;
        Ui(() => r = MessageBox.Show(this, "Se va a publicar en internet, en github.com/" + Nucleo.Repo + ":\n\n" + string.Join("\n", c.ToArray()) + "\n\n¿Compartir?", "Compartir mis mods", MessageBoxButtons.YesNo, MessageBoxIcon.Question));
        if (r != DialogResult.Yes) { Decir("No se ha compartido nada.", 0); return; }
        string s = Path.Combine(Nucleo.Base, "para_subir");
        if (Directory.Exists(s)) Directory.Delete(s, true);
        Nucleo.Preparar(l, s); Nucleo.Publicar(s);
        Decir("Compartido. A tus amigos les llega en unos minutos.", 100);
    }
}

public static class Programa
{
    [STAThread]
    public static int Main(string[] a)
    {
        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        if (a.Length > 0)
        {
            // Modo sin ventana, para pruebas y para preparar la primera publicacion.
            string reg = Path.Combine(Nucleo.Base, "registro.txt"); Directory.CreateDirectory(Nucleo.Base);
            try
            {
                bool sin; string r = "";
                if (a[0] == "--preparar") { var antes = new Lista(); if (File.Exists(Path.Combine(a[1], "mods.json"))) antes = Lista.Leer(File.ReadAllText(Path.Combine(a[1], "mods.json"))); r = Nucleo.Preparar(antes, Path.GetFullPath(a[1])).Mods.Count + " mods preparados"; }
                else if (a[0] == "--instalar") { var l = Nucleo.ObtenerLista(out sin); bool ya = Nucleo.AlDia(l); if (!ya) Nucleo.Instalar(l); r = ya ? "Ya estaba al día" : "Instalado; al día: " + Nucleo.AlDia(l); }
                else if (a[0] == "--jugar") r = Nucleo.EsperarCarga(Nucleo.Jugar(Nucleo.Perfil), 120);
                else throw new Aviso("Orden desconocida.");
                File.WriteAllText(reg, "OK " + r); return 0;
            }
            catch (Exception e) { File.WriteAllText(reg, "ERROR " + e.Message); return 1; }
        }
        Application.EnableVisualStyles();
        Application.Run(new Ventana());
        return 0;
    }
}
