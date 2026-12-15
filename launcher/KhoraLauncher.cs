// Khôra : installeur et mises à jour.
//
// Un seul programme pour les joueurs. À chaque lancement il lit la liste des fichiers du serveur de
// mise à jour (manifest.signed : la liste et sa signature, voir Signed), télécharge ce qui manque ou a changé dans son propre dossier de jeu
// (%APPDATA%\khora), installe le profil Fabric dans le launcher officiel de Minecraft et y
// inscrit une installation « Khôra », puis ouvre le launcher officiel : le joueur n'a plus
// qu'à cliquer sur Jouer. La connexion au compte reste celle du launcher officiel.
//
// Compilé par tools/make_launcher.py avec le compilateur C# livré avec Windows (C# 5, .NET Framework 4).
// Essai sans fenêtre : KhoraLauncher.exe --check (tout sauf ouvrir le launcher officiel) ;
// variables d'essai : KHORA_PACK_URL (version d'essai seulement, compilée avec /define:ESSAI), KHORA_GAME_DIR, KHORA_MC_DIR, KHORA_APPDATA (remplace
// %APPDATA% ; prime sur KHORA_GAME_DIR).

using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Numerics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

// (Éditeur et description inscrits dans l'exe : un exe anonyme inquiète davantage les antivirus.)
[assembly: AssemblyTitle("Khôra Launcher")]
[assembly: AssemblyDescription("Launcher du serveur Minecraft Khôra : installe et met à jour les mods, puis ouvre le launcher officiel de Minecraft.")]
[assembly: AssemblyCompany("Khôra (playkhora.com)")]
[assembly: AssemblyProduct("Khôra Launcher")]
[assembly: AssemblyCopyright("© 2026 Khôra")]
[assembly: AssemblyVersion("1.18.0.0")]
[assembly: AssemblyFileVersion("1.18.0.0")]

namespace Khora
{
    static class Program
    {
        /// Numéro de ce programme : quand la liste du serveur en annonce un plus grand, il se remplace lui-même.
        public const int VERSION = 18;
        /// Aucune liste signée avant cet instant (secondes depuis 1970, le jour où ce programme a été écrit) n'est acceptée,
        /// même sur un PC qui n'en a encore gardé aucune : un ancien paquet, bien signé, ne peut pas être resservi à un
        /// nouveau joueur.
        public const long FIRST_SERIAL = 1796944531;
        /// Adresse du dossier de mise à jour, inscrite à la compilation (voir tools/make_launcher.py).
        public const string BASE_URL = "@BASE_URL@";

        public static string GameDir, McDir, BaseUrl;
        static StreamWriter log;

        [STAThread]
        static int Main(string[] args)
        {
            // (--shot <file> [0|1|2|3][:<lang>]: the window as it looks, working, ready, asking the language, or with the choice
            // opened from its button, drawn into a picture, in that language ; nothing is downloaded. To look at it while it is made.)
            if (args.Length >= 2 && args[0] == "--shot")
            {
                string mode = args.Length > 2 ? args[2].Split(':')[0] : "0";
                Tr.Set(args.Length > 2 && args[2].Contains(":") ? args[2].Split(':')[1] : "fr_fr");
                using (MainForm form = new MainForm(mode == "3" ? 4 : mode == "2" ? 3 : mode == "1" ? 2 : 1))
                using (Bitmap picture = new Bitmap(form.ClientSize.Width, form.ClientSize.Height))
                {
                    form.CreateControl();
#if STORE
                    if (mode.Length == 2 && mode[0] == 'b') { GameDir = @"C:\Users\Joueur\Khora"; form.BoxForShot(mode[1] - '0'); }
#endif
#if ESSAI
                    if (Env("KHORA_ESSAI_STATUS", "") != "") form.StatusForTest(Tr.Key(Env("KHORA_ESSAI_STATUS", "")));
                    if (Env("KHORA_ESSAI_CLICK", "") != "")
                    {
                        GameDir = Path.Combine(Env("KHORA_APPDATA", ""), "khora");
                        form.ClickForTest(Env("KHORA_ESSAI_CLICK", ""));
                    }
#endif
                    if (args.Length > 3)
                    {
                        // (With a film: it is given four seconds to open and play, then the window is drawn.)
                        form.StartFilm(args[3]);
                        DateTime until = DateTime.UtcNow.AddSeconds(4);
                        while (DateTime.UtcNow < until) { Application.DoEvents(); form.Refresh(); Thread.Sleep(30); }
                        File.WriteAllText(args[1] + ".txt", form.FilmState());
                    }
                    form.DrawToBitmap(picture, new Rectangle(Point.Empty, form.ClientSize));
                    picture.Save(args[1]);
                }
                return 0;
            }
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            string appData = Env("KHORA_APPDATA", Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
            McDir = Env("KHORA_MC_DIR", Path.Combine(appData, ".minecraft"));
            // (Essais : KHORA_GAME_DIR donne le dossier du jeu, sauf si KHORA_APPDATA est donnée.)
            GameDir = Env("KHORA_APPDATA", "") != "" ? Path.Combine(appData, "khora") : Env("KHORA_GAME_DIR", Path.Combine(appData, "khora"));
#if STORE
            // Variante du Microsoft Store (paquet MSIX). Windows redirige vers un dossier privé du paquet tout dossier
            // NEUF créé dans AppData : le jeu, lancé hors du paquet, n'y verrait ni les mods ni la planète (essai du
            // 2026-12-12). Le dossier du jeu d'un nouveau joueur est donc dans son profil, hors d'AppData. Un joueur qui a
            // déjà le dossier %APPDATA%\khora (installé par le launcher classique) le garde : un dossier qui existe déjà
            // sur le vrai disque n'est pas redirigé.
            // (Essais : KHORA_PROFIL remplace le dossier du profil ; KHORA_GAME_DIR, donnée seule, prime toujours.)
            if (Env("KHORA_APPDATA", "") != "" || Env("KHORA_GAME_DIR", "") == "")
            {
                string before = Path.Combine(appData, "khora");
                bool had = File.Exists(Path.Combine(before, "manifest.signed")) || Directory.Exists(Path.Combine(before, "mods"));
                GameDir = had ? before : Path.Combine(Env("KHORA_PROFIL", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), "Khora");
            }
#endif
            // (Version 17 : l'adresse des mises à jour est celle inscrite dans le programme, rien d'autre : aucun fichier
            // posé à côté du programme n'est lu, et la variable KHORA_PACK_URL ne l'est que par la version d'essai, qui
            // n'est jamais donnée aux joueurs.)
            BaseUrl = BASE_URL;
#if ESSAI
            BaseUrl = Env("KHORA_PACK_URL", BASE_URL);
#endif
            if (!BaseUrl.EndsWith("/")) BaseUrl += "/";
            Directory.CreateDirectory(GameDir);
            try { log = new StreamWriter(Path.Combine(GameDir, "launcher.log"), false, Encoding.UTF8); log.AutoFlush = true; }
            catch (Exception)
            {
                // (Held by the launcher that has just replaced itself by this one and is still closing: another file, then.)
                try { log = new StreamWriter(Path.Combine(GameDir, "launcher-suite.log"), false, Encoding.UTF8); log.AutoFlush = true; }
                catch (Exception) { }
            }
#if STORE
            Log("Variante Microsoft Store.");
#endif
            Log("Khôra launcher " + VERSION + " ; mises à jour : " + BaseUrl + " ; jeu : " + GameDir + " ; launcher officiel : " + McDir);
            // (The program this one has just replaced, put aside under ".old". It may still be closing, and Windows then
            // refuses to delete it: tried again for ten seconds, beside the rest of the work.)
            string aside = Application.ExecutablePath + ".old";
            if (File.Exists(aside))
            {
                Thread sweep = new Thread(delegate ()
                {
                    for (int i = 0; i < 40 && File.Exists(aside); i++)
                    {
                        try { File.Delete(aside); }
                        catch (Exception) { Thread.Sleep(250); }
                    }
                });
                sweep.Start();
            }

            bool check = Array.IndexOf(args, "--check") >= 0;
#if ESSAI
            // (Au banc : la version d'essai relancée par un ancien launcher qui vient de se remplacer n'ouvre pas de fenêtre.)
            if (Env("KHORA_ESSAI_CHECK", "") != "") check = true;
#endif
            if (check)
            {
                try
                {
                    Updater updater = new Updater();
                    updater.Status = delegate(string s) { Log(s); };
                    updater.Progress = delegate(double p) { };
                    updater.WaitForLauncherClosed = false;
                    updater.Run();
                    Log("OK");
                    return 0;
                }
                catch (RestartException)
                {
                    // (Pas un échec : le programme s'est remplacé par la nouvelle version, qui démarre.)
                    Log("REMPLACE : la nouvelle version démarre");
                    return 0;
                }
                catch (Exception e)
                {
                    Log("ECHEC : " + e);
                    return 1;
                }
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
            return 0;
        }

        static string Env(string name, string otherwise)
        {
            string v = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrEmpty(v) ? otherwise : v;
        }

#if STORE
        public static void CloseLog()
        {
            try { if (log != null) log.Close(); }
            catch (Exception) { }
            log = null;
        }
#endif

        public static void Log(string line)
        {
            try { if (log != null) log.WriteLine(DateTime.Now.ToString("HH:mm:ss") + " " + line); }
            catch (Exception) { }
        }
    }

    /// Une restart demandée : ce programme vient de se remplacer par une version plus récente.
    /// The words of the launcher in the ten languages of Khôra (asked 2026-12-07: "une dizaine de langues, les plus
    /// parlées dans le monde"). A message of the updater travels as Key(id, args) and is put into words only when it is
    /// shown (Show): a player who changes the language sees what is going on in the new one at once ; the log keeps French.
    static class Tr
    {
        /// The codes of the game, in the order of the buttons of the choice.
        public static readonly string[] Codes = { "fr_fr", "en_us", "es_es", "de_de", "pt_br", "ru_ru", "zh_cn", "hi_in", "ar_sa", "id_id" };
        public static readonly string[] Names = { "Français", "English", "Español", "Deutsch", "Português", "Русский", "简体中文", "हिन्दी", "العربية", "Bahasa Indonesia" };
        public static readonly string[] Short = { "FR", "EN", "ES", "DE", "PT", "RU", "中文", "हिन्दी", "عربي", "ID" };
        /// The language shown: its place in Codes.
        public static int Lang;

        // fr, en, es, de, pt, ru, zh, hi, ar, id
        static readonly Dictionary<string, string[]> Words = new Dictionary<string, string[]>
        {
            { "checking", new string[] { "Recherche des mises à jour…", "Checking for updates…", "Buscando actualizaciones…", "Suche nach Updates…",
                "Procurando atualizações…", "Поиск обновлений…", "正在检查更新…", "अपडेट की जाँच हो रही है…", "جارٍ البحث عن تحديثات…", "Memeriksa pembaruan…" } },
            { "offline", new string[] { "Serveur de mise à jour injoignable : dernière version installée conservée.", "Update server unreachable: keeping the last installed version.",
                "No se puede contactar con el servidor de actualizaciones: se mantiene la última versión instalada.", "Update-Server nicht erreichbar: Die zuletzt installierte Version wird behalten.",
                "Servidor de atualização inacessível: a última versão instalada foi mantida.", "Сервер обновлений недоступен: оставлена последняя установленная версия.",
                "无法连接更新服务器：将使用已安装的最新版本。", "अपडेट सर्वर से संपर्क नहीं हो सका: पिछला इंस्टॉल किया गया संस्करण रखा गया है।",
                "تعذّر الوصول إلى خادم التحديثات: سيتم الإبقاء على آخر إصدار مثبَّت.", "Server pembaruan tidak dapat dihubungi: versi terakhir yang terpasang tetap digunakan." } },
            { "uptodate", new string[] { "Le jeu est à jour.", "The game is up to date.", "El juego está actualizado.", "Das Spiel ist auf dem neuesten Stand.",
                "O jogo está atualizado.", "Игра обновлена.", "游戏已是最新版本。", "गेम अप टू डेट है।", "اللعبة محدَّثة.", "Game sudah versi terbaru." } },
            { "self_update", new string[] { "Mise à jour du programme Khôra…", "Updating the Khôra launcher…", "Actualizando el launcher de Khôra…", "Khôra-Launcher wird aktualisiert…",
                "Atualizando o launcher do Khôra…", "Обновление лаунчера Khôra…", "正在更新 Khôra 启动器…", "Khôra लॉन्चर अपडेट हो रहा है…", "جارٍ تحديث مشغّل Khôra…", "Memperbarui launcher Khôra…" } },
            { "downloading", new string[] { "Téléchargement de {0}…", "Downloading {0}…", "Descargando {0}…", "{0} wird heruntergeladen…",
                "Baixando {0}…", "Загрузка {0}…", "正在下载 {0}…", "{0} डाउनलोड हो रहा है…", "جارٍ تنزيل {0}…", "Mengunduh {0}…" } },
            { "fabric", new string[] { "Installation de Fabric…", "Installing Fabric…", "Instalando Fabric…", "Fabric wird installiert…",
                "Instalando o Fabric…", "Установка Fabric…", "正在安装 Fabric…", "Fabric इंस्टॉल हो रहा है…", "جارٍ تثبيت Fabric…", "Memasang Fabric…" } },
            { "close_mc", new string[] { "Ferme le launcher Minecraft pour continuer (il sera rouvert ensuite)…", "Close the Minecraft Launcher to continue (it will be opened again afterwards)…",
                "Cierra el launcher de Minecraft para continuar (se volverá a abrir después)…", "Schließe den Minecraft Launcher, um fortzufahren (er wird danach wieder geöffnet)…",
                "Feche o launcher do Minecraft para continuar (ele será reaberto depois)…", "Закрой лаунчер Minecraft, чтобы продолжить (потом он откроется снова)…",
                "请关闭 Minecraft 启动器以继续（之后会重新打开）…", "जारी रखने के लिए Minecraft लॉन्चर बंद करो (बाद में वह फिर से खुल जाएगा)…",
                "أغلق مشغّل Minecraft للمتابعة (سيُعاد فتحه بعد ذلك)…", "Tutup launcher Minecraft untuk melanjutkan (nanti akan dibuka lagi)…" } },
            { "unreachable", new string[] { "Impossible de joindre le serveur de mise à jour.\n{0}", "Cannot reach the update server.\n{0}",
                "No se puede contactar con el servidor de actualizaciones.\n{0}", "Der Update-Server ist nicht erreichbar.\n{0}",
                "Não foi possível conectar ao servidor de atualização.\n{0}", "Не удалось связаться с сервером обновлений.\n{0}",
                "无法连接更新服务器。\n{0}", "अपडेट सर्वर से संपर्क नहीं हो सका।\n{0}", "تعذّر الوصول إلى خادم التحديثات.\n{0}", "Tidak dapat menghubungi server pembaruan.\n{0}" } },
            { "bad_self", new string[] { "Le nouveau programme reçu est abîmé (empreinte différente).", "The new launcher received is damaged (checksum mismatch).",
                "El nuevo launcher recibido está dañado (la huella no coincide).", "Der neue Launcher ist beschädigt (Prüfsumme stimmt nicht).",
                "O novo launcher recebido está corrompido (assinatura diferente).", "Полученный новый лаунчер повреждён (контрольная сумма не совпадает).",
                "收到的新启动器已损坏（校验值不符）。", "मिला हुआ नया लॉन्चर खराब है (चेकसम मेल नहीं खाता)।", "المشغّل الجديد المستلَم تالف (بصمة غير مطابقة).", "Launcher baru yang diterima rusak (checksum tidak cocok)." } },
            { "bad_signature", new string[] { "La mise à jour n'a pas pu être vérifiée (signature invalide).\nRien n'a été modifié sur ton PC. Réessaie plus tard ; si cela dure : playkhora.com/discord",
                "The update could not be verified (invalid signature).\nNothing was changed on your PC. Try again later; if it lasts: playkhora.com/discord",
                "No se pudo verificar la actualización (firma no válida).\nNo se ha modificado nada en tu PC. Inténtalo más tarde; si continúa: playkhora.com/discord",
                "Das Update konnte nicht überprüft werden (ungültige Signatur).\nAuf deinem PC wurde nichts verändert. Versuche es später erneut; falls es anhält: playkhora.com/discord",
                "Não foi possível verificar a atualização (assinatura inválida).\nNada foi alterado no seu PC. Tente mais tarde; se continuar: playkhora.com/discord",
                "Не удалось проверить обновление (недействительная подпись).\nНа твоём ПК ничего не изменено. Попробуй позже; если не проходит: playkhora.com/discord",
                "无法验证更新（签名无效）。\n你的电脑上没有任何改动。请稍后再试；如果一直如此：playkhora.com/discord",
                "अपडेट की जाँच नहीं हो सकी (हस्ताक्षर अमान्य)।\nतुम्हारे PC पर कुछ नहीं बदला गया। बाद में फिर कोशिश करो; अगर ऐसा ही रहे: playkhora.com/discord",
                "تعذّر التحقق من التحديث (توقيع غير صالح).\nلم يتغيّر شيء على حاسوبك. حاول لاحقًا؛ وإن استمر ذلك: playkhora.com/discord",
                "Pembaruan tidak dapat diverifikasi (tanda tangan tidak valid).\nTidak ada yang diubah di PC-mu. Coba lagi nanti; jika terus terjadi: playkhora.com/discord" } },
            { "bad_signature_play", new string[] { "Mise à jour non vérifiée : rien n'a été modifié. Tu peux jouer avec la version déjà installée.",
                "Update not verified: nothing was changed. You can play with the version already installed.",
                "Actualización no verificada: no se ha modificado nada. Puedes jugar con la versión ya instalada.",
                "Update nicht überprüft: Es wurde nichts verändert. Du kannst mit der bereits installierten Version spielen.",
                "Atualização não verificada: nada foi alterado. Você pode jogar com a versão já instalada.",
                "Обновление не проверено: ничего не изменено. Можно играть с уже установленной версией.",
                "更新未通过验证：没有任何改动。你可以用已安装的版本进行游戏。",
                "अपडेट की जाँच नहीं हुई: कुछ नहीं बदला गया। तुम पहले से इंस्टॉल संस्करण से खेल सकते हो।",
                "لم يتم التحقق من التحديث: لم يتغيّر شيء. يمكنك اللعب بالنسخة المثبّتة.",
                "Pembaruan tidak terverifikasi: tidak ada yang diubah. Kamu bisa bermain dengan versi yang sudah terpasang." } },
            { "bad_file", new string[] { "Fichier reçu abîmé : {0}", "Damaged file received: {0}", "Archivo recibido dañado: {0}", "Beschädigte Datei empfangen: {0}",
                "Arquivo recebido corrompido: {0}", "Получен повреждённый файл: {0}", "收到的文件已损坏：{0}", "मिली हुई फ़ाइल खराब है: {0}", "الملف المستلَم تالف: {0}", "File yang diterima rusak: {0}" } },
            { "no_official", new string[] { "Le launcher officiel de Minecraft n'a pas été trouvé.\nInstalle-le et lance-le une fois, puis relance Khôra.",
                "The official Minecraft Launcher was not found.\nInstall it and run it once, then start Khôra again.",
                "No se encontró el launcher oficial de Minecraft.\nInstálalo y ábrelo una vez, luego vuelve a abrir Khôra.",
                "Der offizielle Minecraft Launcher wurde nicht gefunden.\nInstalliere ihn und starte ihn einmal, dann starte Khôra neu.",
                "O launcher oficial do Minecraft não foi encontrado.\nInstale-o e abra-o uma vez, depois abra o Khôra de novo.",
                "Официальный лаунчер Minecraft не найден.\nУстанови его и запусти один раз, затем снова открой Khôra.",
                "未找到官方 Minecraft 启动器。\n请安装并运行一次，然后重新启动 Khôra。",
                "आधिकारिक Minecraft लॉन्चर नहीं मिला।\nउसे इंस्टॉल करके एक बार चलाओ, फिर Khôra दोबारा शुरू करो।",
                "لم يُعثر على مشغّل Minecraft الرسمي.\nثبّته وشغّله مرة واحدة، ثم أعد تشغيل Khôra.",
                "Launcher resmi Minecraft tidak ditemukan.\nPasang dan jalankan sekali, lalu buka Khôra lagi." } },
            { "opening", new string[] { "Ouverture du launcher Minecraft : choisis « Khôra » puis Jouer.", "Opening the Minecraft Launcher: choose “Khôra”, then Play.",
                "Abriendo el launcher de Minecraft: elige «Khôra» y luego Jugar.", "Minecraft Launcher wird geöffnet: Wähle „Khôra“ und dann Spielen.",
                "Abrindo o launcher do Minecraft: escolha “Khôra” e depois Jogar.", "Открывается лаунчер Minecraft: выбери «Khôra», затем «Играть».",
                "正在打开 Minecraft 启动器：选择“Khôra”，然后点击“开始游戏”。", "Minecraft लॉन्चर खुल रहा है: “Khôra” चुनो, फिर “खेलें” दबाओ।",
                "جارٍ فتح مشغّل Minecraft: اختر «Khôra» ثم «العب».", "Membuka launcher Minecraft: pilih “Khôra”, lalu Main." } },
            { "not_found", new string[] { "Launcher Minecraft introuvable : ouvre-le toi-même et choisis l'installation « Khôra ».",
                "Minecraft Launcher not found: open it yourself and choose the “Khôra” installation.",
                "No se encontró el launcher de Minecraft: ábrelo tú mismo y elige la instalación «Khôra».",
                "Minecraft Launcher nicht gefunden: Öffne ihn selbst und wähle die Installation „Khôra“.",
                "Launcher do Minecraft não encontrado: abra-o você mesmo e escolha a instalação “Khôra”.",
                "Лаунчер Minecraft не найден: открой его сам и выбери установку «Khôra».",
                "找不到 Minecraft 启动器：请自行打开并选择“Khôra”安装配置。",
                "Minecraft लॉन्चर नहीं मिला: उसे खुद खोलो और “Khôra” इंस्टॉलेशन चुनो।",
                "لم يُعثر على مشغّل Minecraft: افتحه بنفسك واختر التثبيت «Khôra».",
                "Launcher Minecraft tidak ditemukan: buka sendiri dan pilih instalasi “Khôra”." } },
            { "store_note", new string[] {
                "Le launcher Minecraft du Microsoft Store ne démarre pas sur ce PC en ce moment (erreur Windows 0x800705b4).\n\nKhôra ouvre donc le launcher Minecraft classique de Mojang, maintenant et les prochaines fois.\n\nLa première fois : connecte-toi avec ton compte Microsoft, puis choisis « Khôra » et Jouer.",
                "The Microsoft Store Minecraft Launcher will not start on this PC right now (Windows error 0x800705b4).\n\nKhôra therefore opens Mojang's classic Minecraft Launcher, now and from now on.\n\nThe first time: sign in with your Microsoft account, then choose “Khôra” and Play.",
                "El launcher de Minecraft de Microsoft Store no se inicia en este PC por ahora (error de Windows 0x800705b4).\n\nPor eso Khôra abre el launcher clásico de Minecraft de Mojang, ahora y las próximas veces.\n\nLa primera vez: inicia sesión con tu cuenta Microsoft, luego elige «Khôra» y Jugar.",
                "Der Minecraft Launcher aus dem Microsoft Store startet auf diesem PC gerade nicht (Windows-Fehler 0x800705b4).\n\nKhôra öffnet deshalb den klassischen Minecraft Launcher von Mojang, jetzt und in Zukunft.\n\nBeim ersten Mal: Melde dich mit deinem Microsoft-Konto an, wähle dann „Khôra“ und Spielen.",
                "O launcher do Minecraft da Microsoft Store não está iniciando neste PC no momento (erro do Windows 0x800705b4).\n\nPor isso o Khôra abre o launcher clássico do Minecraft da Mojang, agora e nas próximas vezes.\n\nNa primeira vez: entre com sua conta Microsoft, depois escolha “Khôra” e Jogar.",
                "Лаунчер Minecraft из Microsoft Store сейчас не запускается на этом ПК (ошибка Windows 0x800705b4).\n\nПоэтому Khôra открывает классический лаунчер Minecraft от Mojang — сейчас и в дальнейшем.\n\nВ первый раз: войди в свою учётную запись Microsoft, затем выбери «Khôra» и «Играть».",
                "Microsoft Store 版 Minecraft 启动器目前无法在此电脑上启动（Windows 错误 0x800705b4）。\n\n因此 Khôra 将打开 Mojang 的经典版 Minecraft 启动器，现在及以后都是如此。\n\n第一次使用时：请用你的 Microsoft 账户登录，然后选择“Khôra”并点击“开始游戏”。",
                "Microsoft Store वाला Minecraft लॉन्चर अभी इस PC पर शुरू नहीं हो रहा है (Windows त्रुटि 0x800705b4)।\n\nइसलिए Khôra अब और आगे से Mojang का क्लासिक Minecraft लॉन्चर खोलेगा।\n\nपहली बार: अपने Microsoft अकाउंट से लॉग इन करो, फिर “Khôra” चुनो और “खेलें” दबाओ।",
                "مشغّل Minecraft من متجر Microsoft لا يعمل على هذا الحاسوب حاليًا (خطأ Windows ‏0x800705b4).\n\nلذلك يفتح Khôra مشغّل Minecraft الكلاسيكي من Mojang، الآن وفي المرات القادمة.\n\nفي المرة الأولى: سجّل الدخول بحساب Microsoft الخاص بك، ثم اختر «Khôra» واضغط «العب».",
                "Launcher Minecraft dari Microsoft Store saat ini tidak bisa berjalan di PC ini (kesalahan Windows 0x800705b4).\n\nKarena itu Khôra membuka launcher Minecraft klasik dari Mojang, sekarang dan seterusnya.\n\nPertama kali: masuk dengan akun Microsoft kamu, lalu pilih “Khôra” dan Main." } },
            { "mc_store", new string[] { "Launcher Minecraft : Microsoft Store (cliquer pour changer)", "Minecraft Launcher: Microsoft Store (click to change)", "Launcher de Minecraft: Microsoft Store (clic para cambiar)", "Minecraft Launcher: Microsoft Store (zum Ändern klicken)", "Launcher do Minecraft: Microsoft Store (clique para mudar)", "Лаунчер Minecraft: Microsoft Store (нажми, чтобы сменить)", "Minecraft 启动器：Microsoft Store（点击切换）", "Minecraft लॉन्चर: Microsoft Store (बदलने के लिए क्लिक करो)", "مشغّل Minecraft: متجر Microsoft (انقر للتغيير)", "Launcher Minecraft: Microsoft Store (klik untuk mengganti)" } },
            { "mc_classic", new string[] { "Launcher Minecraft : classique (cliquer pour changer)", "Minecraft Launcher: classic (click to change)", "Launcher de Minecraft: clásico (clic para cambiar)", "Minecraft Launcher: klassisch (zum Ändern klicken)", "Launcher do Minecraft: clássico (clique para mudar)", "Лаунчер Minecraft: классический (нажми, чтобы сменить)", "Minecraft 启动器：经典版（点击切换）", "Minecraft लॉन्चर: क्लासिक (बदलने के लिए क्लिक करो)", "مشغّل Minecraft: الكلاسيكي (انقر للتغيير)", "Launcher Minecraft: klasik (klik untuk mengganti)" } },
#if STORE
            // (Variante du Microsoft Store, 2026-12-15 : accueil sans Minecraft, retrait de Khôra.)
            { "w_title", new string[] { "Bienvenue sur Khôra", "Welcome to Khôra", "Bienvenido a Khôra", "Willkommen bei Khôra", "Boas-vindas ao Khôra", "Добро пожаловать в Khôra", "欢迎来到 Khôra", "Khôra में स्वागत है", "أهلًا بك في Khôra", "Selamat datang di Khôra" } },
            { "w_text", new string[] { "Khôra est un serveur Minecraft: Java Edition sur une planète cube. Cette application y prépare ton jeu.\n\nMinecraft n'a pas encore été trouvé sur ce PC. Installe Minecraft: Java Edition, ouvre son launcher une fois, puis clique sur Réessayer.", "Khôra is a Minecraft: Java Edition server on a cube-shaped planet. This app gets your game ready for it.\n\nMinecraft was not found on this PC yet. Install Minecraft: Java Edition, open its launcher once, then click Try again.", "Khôra es un servidor de Minecraft: Java Edition en un planeta cúbico. Esta aplicación prepara tu juego.\n\nAún no se ha encontrado Minecraft en este PC. Instala Minecraft: Java Edition, abre su launcher una vez y haz clic en Reintentar.", "Khôra ist ein Minecraft: Java Edition-Server auf einem würfelförmigen Planeten. Diese App bereitet dein Spiel darauf vor.\n\nMinecraft wurde auf diesem PC noch nicht gefunden. Installiere Minecraft: Java Edition, öffne den Launcher einmal und klicke dann auf Erneut versuchen.", "Khôra é um servidor de Minecraft: Java Edition em um planeta cúbico. Este aplicativo prepara o seu jogo.\n\nO Minecraft ainda não foi encontrado neste PC. Instale o Minecraft: Java Edition, abra o launcher uma vez e clique em Tentar de novo.", "Khôra — сервер Minecraft: Java Edition на планете-кубе. Это приложение готовит к нему твою игру.\n\nMinecraft на этом ПК пока не найден. Установи Minecraft: Java Edition, открой его лаунчер один раз и нажми «Повторить».", "Khôra 是一个位于立方体星球上的 Minecraft: Java Edition 服务器。本应用会为你准备好游戏。\n\n尚未在此电脑上找到 Minecraft。请安装 Minecraft: Java Edition，打开一次启动器，然后点击“重试”。", "Khôra घन के आकार के ग्रह पर बना Minecraft: Java Edition सर्वर है। यह ऐप उसके लिए तुम्हारा गेम तैयार करता है।\n\nइस PC पर अभी Minecraft नहीं मिला। Minecraft: Java Edition इंस्टॉल करो, उसका लॉन्चर एक बार खोलो, फिर “दोबारा कोशिश करो” दबाओ।", "Khôra خادم Minecraft: Java Edition على كوكب مكعّب. يجهّز هذا التطبيق لعبتك له.\n\nلم يُعثر على Minecraft على هذا الحاسوب بعد. ثبّت Minecraft: Java Edition وافتح مشغّله مرة واحدة، ثم انقر على «إعادة المحاولة».", "Khôra adalah server Minecraft: Java Edition di planet berbentuk kubus. Aplikasi ini menyiapkan game kamu.\n\nMinecraft belum ditemukan di PC ini. Pasang Minecraft: Java Edition, buka launcher-nya sekali, lalu klik Coba lagi." } },
            { "w_open", new string[] { "Minecraft est installé, mais son launcher n'a jamais été ouvert sur ce PC.\n\nOuvre-le une fois, connecte-toi, puis reviens ici et clique sur Réessayer.", "Minecraft is installed, but its launcher has never been opened on this PC.\n\nOpen it once, sign in, then come back here and click Try again.", "Minecraft está instalado, pero su launcher nunca se ha abierto en este PC.\n\nÁbrelo una vez, inicia sesión, vuelve aquí y haz clic en Reintentar.", "Minecraft ist installiert, aber der Launcher wurde auf diesem PC noch nie geöffnet.\n\nÖffne ihn einmal, melde dich an, komm dann zurück und klicke auf Erneut versuchen.", "O Minecraft está instalado, mas o launcher nunca foi aberto neste PC.\n\nAbra-o uma vez, entre na sua conta, volte aqui e clique em Tentar de novo.", "Minecraft установлен, но его лаунчер на этом ПК ещё не открывали.\n\nОткрой его один раз, войди в аккаунт, затем вернись сюда и нажми «Повторить».", "Minecraft 已安装，但此电脑上从未打开过它的启动器。\n\n请打开一次并登录，然后回到这里点击“重试”。", "Minecraft इंस्टॉल है, लेकिन इस PC पर उसका लॉन्चर कभी नहीं खोला गया।\n\nउसे एक बार खोलो, लॉग इन करो, फिर यहाँ लौटकर “दोबारा कोशिश करो” दबाओ।", "Minecraft مثبَّت، لكن مشغّله لم يُفتح قط على هذا الحاسوب.\n\nافتحه مرة واحدة وسجّل الدخول، ثم عد إلى هنا وانقر على «إعادة المحاولة».", "Minecraft sudah terpasang, tetapi launcher-nya belum pernah dibuka di PC ini.\n\nBuka sekali, masuk ke akunmu, lalu kembali ke sini dan klik Coba lagi." } },
            { "b_site", new string[] { "Site de Minecraft", "Minecraft website", "Sitio de Minecraft", "Minecraft-Website", "Site do Minecraft", "Сайт Minecraft", "Minecraft 官网", "Minecraft की साइट", "موقع Minecraft", "Situs Minecraft" } },
            { "b_open", new string[] { "Ouvrir Minecraft", "Open Minecraft", "Abrir Minecraft", "Minecraft öffnen", "Abrir o Minecraft", "Открыть Minecraft", "打开 Minecraft", "Minecraft खोलो", "فتح Minecraft", "Buka Minecraft" } },
            { "b_retry", new string[] { "Réessayer", "Try again", "Reintentar", "Erneut versuchen", "Tentar de novo", "Повторить", "重试", "दोबारा कोशिश करो", "إعادة المحاولة", "Coba lagi" } },
            { "remove", new string[] { "Retirer Khôra de ce PC", "Remove Khôra from this PC", "Quitar Khôra de este PC", "Khôra von diesem PC entfernen", "Remover o Khôra deste PC", "Удалить Khôra с этого ПК", "从此电脑移除 Khôra", "इस PC से Khôra हटाओ", "إزالة Khôra من هذا الحاسوب", "Hapus Khôra dari PC ini" } },
            { "r_title", new string[] { "Retirer Khôra ?", "Remove Khôra?", "¿Quitar Khôra?", "Khôra entfernen?", "Remover o Khôra?", "Удалить Khôra?", "移除 Khôra？", "Khôra हटाना है?", "إزالة Khôra؟", "Hapus Khôra?" } },
            { "r_text", new string[] { "Le dossier du jeu Khôra part à la Corbeille, avec tes captures d'écran et tes réglages :\n{0}\n\nL'installation « Khôra » est retirée du launcher Minecraft. Tes autres installations et tes mondes ne sont pas touchés.", "The Khôra game folder goes to the Recycle Bin, with your screenshots and settings:\n{0}\n\nThe “Khôra” installation is removed from the Minecraft Launcher. Your other installations and worlds are not touched.", "La carpeta del juego Khôra va a la Papelera, con tus capturas y ajustes:\n{0}\n\nLa instalación «Khôra» se quita del launcher de Minecraft. Tus otras instalaciones y mundos no se tocan.", "Der Khôra-Spielordner kommt in den Papierkorb, mit deinen Screenshots und Einstellungen:\n{0}\n\nDie Installation „Khôra“ wird aus dem Minecraft Launcher entfernt. Deine anderen Installationen und Welten bleiben unberührt.", "A pasta do jogo Khôra vai para a Lixeira, com suas capturas de tela e configurações:\n{0}\n\nA instalação “Khôra” é removida do launcher do Minecraft. Suas outras instalações e mundos não são afetados.", "Папка игры Khôra отправится в корзину вместе со снимками экрана и настройками:\n{0}\n\nУстановка «Khôra» будет удалена из лаунчера Minecraft. Другие установки и миры не затрагиваются.", "Khôra 游戏文件夹将移至回收站，其中包括你的截图和设置：\n{0}\n\n“Khôra”安装配置将从 Minecraft 启动器中移除。你的其他安装配置和世界不受影响。", "Khôra का गेम फ़ोल्डर तुम्हारे स्क्रीनशॉट और सेटिंग्स के साथ रीसायकल बिन में जाएगा:\n{0}\n\n“Khôra” इंस्टॉलेशन Minecraft लॉन्चर से हट जाएगा। तुम्हारे बाकी इंस्टॉलेशन और दुनियाएँ वैसी ही रहेंगी।", "ينتقل مجلد لعبة Khôra إلى سلة المحذوفات مع لقطات الشاشة والإعدادات:\n{0}\n\nيُزال تثبيت «Khôra» من مشغّل Minecraft. لا تتأثر تثبيتاتك وعوالمك الأخرى.", "Folder game Khôra dipindahkan ke Recycle Bin, beserta tangkapan layar dan pengaturanmu:\n{0}\n\nInstalasi “Khôra” dihapus dari launcher Minecraft. Instalasi dan dunia lainmu tidak diubah." } },
            { "b_remove", new string[] { "Retirer", "Remove", "Quitar", "Entfernen", "Remover", "Удалить", "移除", "हटाओ", "إزالة", "Hapus" } },
            { "b_cancel", new string[] { "Annuler", "Cancel", "Cancelar", "Abbrechen", "Cancelar", "Отмена", "取消", "रद्द करो", "إلغاء", "Batal" } },
            { "d_title", new string[] { "Khôra est retiré", "Khôra has been removed", "Khôra se ha quitado", "Khôra wurde entfernt", "O Khôra foi removido", "Khôra удалён", "Khôra 已移除", "Khôra हटा दिया गया", "أُزيل Khôra", "Khôra sudah dihapus" } },
            { "d_text", new string[] { "Pour finir, désinstalle l'application dans les Paramètres de Windows, rubrique Applications.\n\nSi tu relances l'application, Khôra se réinstalle.", "To finish, uninstall the app in Windows Settings, under Apps.\n\nIf you start the app again, Khôra is installed again.", "Para terminar, desinstala la aplicación en Configuración de Windows, sección Aplicaciones.\n\nSi vuelves a abrir la aplicación, Khôra se instala de nuevo.", "Deinstalliere zum Schluss die App in den Windows-Einstellungen unter Apps.\n\nWenn du die App erneut startest, wird Khôra wieder installiert.", "Para terminar, desinstale o aplicativo nas Configurações do Windows, em Aplicativos.\n\nSe você abrir o aplicativo de novo, o Khôra será reinstalado.", "В завершение удали приложение в параметрах Windows, раздел «Приложения».\n\nЕсли снова запустить приложение, Khôra установится заново.", "最后，请在 Windows 设置的“应用”中卸载本应用。\n\n如果再次启动本应用，Khôra 会重新安装。", "आख़िर में Windows सेटिंग्स के ऐप्स भाग से यह ऐप अनइंस्टॉल करो।\n\nऐप दोबारा चलाने पर Khôra फिर से इंस्टॉल हो जाएगा।", "للانتهاء، ألغِ تثبيت التطبيق من إعدادات Windows ضمن «التطبيقات».\n\nإذا شغّلت التطبيق مرة أخرى فسيُثبَّت Khôra من جديد.", "Terakhir, hapus instalan aplikasi ini di Pengaturan Windows, bagian Aplikasi.\n\nJika aplikasi dijalankan lagi, Khôra akan terpasang kembali." } },
            { "f_title", new string[] { "Khôra n'a pas pu être retiré", "Khôra could not be removed", "No se pudo quitar Khôra", "Khôra konnte nicht entfernt werden", "Não foi possível remover o Khôra", "Не удалось удалить Khôra", "无法移除 Khôra", "Khôra हटाया नहीं जा सका", "تعذّرت إزالة Khôra", "Khôra tidak bisa dihapus" } },
            { "f_text", new string[] { "Ferme Minecraft et son launcher, puis réessaie.\n\n{0}", "Close Minecraft and its launcher, then try again.\n\n{0}", "Cierra Minecraft y su launcher, e inténtalo de nuevo.\n\n{0}", "Schließe Minecraft und den Launcher und versuche es erneut.\n\n{0}", "Feche o Minecraft e o launcher e tente de novo.\n\n{0}", "Закрой Minecraft и его лаунчер и попробуй снова.\n\n{0}", "请关闭 Minecraft 及其启动器，然后重试。\n\n{0}", "Minecraft और उसका लॉन्चर बंद करो, फिर कोशिश करो।\n\n{0}", "أغلق Minecraft ومشغّله ثم حاول مرة أخرى.\n\n{0}", "Tutup Minecraft dan launcher-nya, lalu coba lagi.\n\n{0}" } },
            { "unofficial", new string[] { "Produit non officiel, sans lien avec Mojang ni Microsoft", "Unofficial product, not associated with Mojang or Microsoft", "Producto no oficial, sin relación con Mojang ni Microsoft", "Inoffizielles Produkt, nicht mit Mojang oder Microsoft verbunden", "Produto não oficial, sem ligação com a Mojang ou a Microsoft", "Неофициальный продукт, не связан с Mojang и Microsoft", "非官方产品，与 Mojang 和 Microsoft 无关", "अनौपचारिक उत्पाद, Mojang या Microsoft से संबद्ध नहीं", "منتج غير رسمي، لا علاقة له بـ Mojang أو Microsoft", "Produk tidak resmi, tidak terkait dengan Mojang atau Microsoft" } },
            { "l_rules", new string[] { "Règlement", "Rules", "Reglas", "Regeln", "Regras", "Правила", "规则", "नियम", "القواعد", "Aturan" } },
            { "l_terms", new string[] { "Conditions", "Terms", "Condiciones", "Bedingungen", "Condições", "Условия", "条款", "शर्तें", "الشروط", "Ketentuan" } },
            { "b_close", new string[] { "Fermer", "Close", "Cerrar", "Schließen", "Fechar", "Закрыть", "关闭", "बंद करो", "إغلاق", "Tutup" } },
#endif
            { "play", new string[] { "JOUER", "PLAY", "JUGAR", "SPIELEN", "JOGAR", "ИГРАТЬ", "开始游戏", "खेलें", "العب", "MAIN" } },
            { "choose", new string[] { "Choisis ta langue", "Choose your language", "Elige tu idioma", "Wähle deine Sprache", "Escolha seu idioma",
                "Выбери язык", "选择你的语言", "अपनी भाषा चुनो", "اختر لغتك", "Pilih bahasamu" } },
            { "version", new string[] { "Version {0}", "Version {0}", "Versión {0}", "Version {0}", "Versão {0}", "Версия {0}", "版本 {0}", "संस्करण {0}", "الإصدار {0}", "Versi {0}" } },
        };

        /// A message to be put into words when it is shown.
        public static string Key(string id, params string[] args)
        {
            StringBuilder b = new StringBuilder("\u0001").Append(id);
            foreach (string a in args) b.Append('\u0002').Append(a);
            return b.Append('\u0003').ToString();
        }

        public static string T(string id, params object[] args)
        {
            return In(Lang, id, args);
        }

        static string In(int lang, string id, object[] args)
        {
            string[] all;
            if (!Words.TryGetValue(id, out all)) return id;
            return args.Length == 0 ? all[lang] : string.Format(all[lang], args);
        }

        /// Every message of Key in a text put into words, in the language shown (or in French, for the log).
        public static string Show(string text) { return Decode(text, Lang); }
        public static string Fr(string text) { return Decode(text, 0); }

        static string Decode(string text, int lang)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('\u0001') < 0) return text;
            StringBuilder out_ = new StringBuilder();
            int at = 0;
            while (at < text.Length)
            {
                int start = text.IndexOf('\u0001', at), end = start < 0 ? -1 : text.IndexOf('\u0003', start);
                if (start < 0 || end < 0) { out_.Append(text, at, text.Length - at); break; }
                out_.Append(text, at, start - at);
                string[] parts = text.Substring(start + 1, end - start - 1).Split('\u0002');
                object[] args = new object[parts.Length - 1];
                for (int n = 1; n < parts.Length; n++) args[n - 1] = parts[n];
                out_.Append(In(lang, parts[0], args));
                at = end + 1;
            }
            return out_.ToString();
        }

        /// One of the ten languages for a code of the game: itself, or the one that reads the same (es_mx: es_es) ; null for none.
        public static string Match(string code)
        {
            if (string.IsNullOrEmpty(code)) return null;
            code = code.Trim().ToLowerInvariant();
            foreach (string c in Codes) if (c == code) return c;
            int cut = code.IndexOf('_');
            string start = cut < 0 ? code : code.Substring(0, cut);
            // (Chinese written in its traditional letters is not simplified Chinese: left to the game.)
            if (start == "zh") return null;
            foreach (string c in Codes) if (c.StartsWith(start + "_")) return c;
            return null;
        }

        public static void Set(string code)
        {
            int at = Array.IndexOf(Codes, code);
            Lang = at < 0 ? 0 : at;
        }

        public static bool Rtl { get { return Codes[Lang] == "ar_sa"; } }

        /// A script whose letters are joined or set apart in their own way: never drawn letter by letter.
        public static bool Complex(int lang) { return Codes[lang] == "zh_cn" || Codes[lang] == "hi_in" || Codes[lang] == "ar_sa"; }

        /// The font that has the letters of that language (Segoe UI has neither Chinese nor Devanagari).
        public static string Family(int lang, bool semibold)
        {
            if (Codes[lang] == "zh_cn") return "Microsoft YaHei UI";
            if (Codes[lang] == "hi_in") return "Nirmala UI";
            return semibold ? "Segoe UI Semibold" : "Segoe UI";
        }
    }

    class RestartException : Exception
    {
        public RestartException() : base("restart") { }
    }

    /// La liste des mises à jour est signée (version 17, 2026-12-10). Jusqu'à la version 16 le launcher croyait
    /// tout ce que le serveur de mise à jour lui servait : qui pouvait écrire sur ce serveur faisait exécuter son
    /// programme chez chaque joueur. Le fichier manifest.signed tient en une ligne de signatures puis la liste :
    ///
    ///     khora-sig1 <signature en base64> [<autre signature en base64>]\n
    ///     <les octets exacts de la liste (manifest.json), jusqu'à la fin du fichier>
    ///
    /// Une signature : RSA, PKCS#1 v1.5, SHA-256, des octets de la liste et d'eux seuls. La liste est acceptée si une
    /// des signatures est celle d'une des clés publiques inscrites ici (la clé courante et la clé de réserve, dont la
    /// partie privée n'est sur aucun serveur). Tout ce que le launcher télécharge ensuite porte son empreinte dans
    /// cette liste. La vérification est écrite ici en entier, sans passer par les fournisseurs de chiffrement de
    /// Windows, qui diffèrent d'une version à l'autre : le bloc attendu est reconstruit et comparé octet par octet.
    static class Signed
    {
        const string Magic = "khora-sig1";
        /// Les modules des clés publiques (hexadécimal, exposant 65537), inscrits à la compilation (tools/make_launcher.py).
        static readonly string[] Keys = { @PUBLIC_KEYS@ };
        static readonly byte[] DigestInfo = { 0x30, 0x31, 0x30, 0x0d, 0x06, 0x09, 0x60, 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x02, 0x01, 0x05, 0x00, 0x04, 0x20 };

        /// Les octets de la liste si le fichier est bien signé ; sinon null, et pourquoi.
        public static byte[] Open(byte[] file, out string why)
        {
            why = null;
            try
            {
                int end = file == null ? -1 : Array.IndexOf(file, (byte) '\n');
                if (end <= 0 || end > 8192) { why = "pas de ligne de signatures"; return null; }
                string[] head = Encoding.ASCII.GetString(file, 0, end).Split(' ');
                if (head[0] != Magic || head.Length < 2) { why = "ligne de signatures inconnue"; return null; }
                byte[] body = new byte[file.Length - end - 1];
                Buffer.BlockCopy(file, end + 1, body, 0, body.Length);
                byte[] hash;
                using (SHA256 sha = SHA256.Create()) hash = sha.ComputeHash(body);
                for (int i = 1; i < head.Length; i++)
                {
                    byte[] signature;
                    try { signature = Convert.FromBase64String(head[i]); }
                    catch (FormatException) { continue; }
                    foreach (string key in Keys) if (Verify(hash, signature, key)) return body;
                }
                why = "aucune signature valide";
                return null;
            }
            catch (Exception e)
            {
                why = e.Message;
                return null;
            }
        }

        static bool Verify(byte[] hash, byte[] signature, string modulusHex)
        {
            int size = modulusHex.Length / 2;
            if (size < 256 || signature.Length != size) return false;
            byte[] modulus = new byte[size];
            for (int i = 0; i < size; i++) modulus[i] = Convert.ToByte(modulusHex.Substring(i * 2, 2), 16);
            BigInteger n = Number(modulus), s = Number(signature);
            if (s.Sign <= 0 || s >= n) return false;
            byte[] little = BigInteger.ModPow(s, 65537, n).ToByteArray();
            byte[] got = new byte[size];
            for (int i = 0; i < little.Length; i++)
            {
                if (i < size) got[size - 1 - i] = little[i];
                else if (little[i] != 0) return false;
            }
            // 00 01 FF … FF 00, puis l'en-tête SHA-256, puis l'empreinte : rien d'autre n'est accepté.
            byte[] want = new byte[size];
            want[1] = 1;
            int tail = DigestInfo.Length + hash.Length;
            for (int i = 2; i < size - tail - 1; i++) want[i] = 0xFF;
            Buffer.BlockCopy(DigestInfo, 0, want, size - tail, DigestInfo.Length);
            Buffer.BlockCopy(hash, 0, want, size - hash.Length, hash.Length);
            int differ = 0;
            for (int i = 0; i < size; i++) differ |= got[i] ^ want[i];
            return differ == 0;
        }

        /// Un nombre positif écrit gros bout d'abord.
        static BigInteger Number(byte[] big)
        {
            byte[] little = new byte[big.Length + 1];
            for (int i = 0; i < big.Length; i++) little[big.Length - 1 - i] = big[i];
            return new BigInteger(little);
        }
    }

    class Updater
    {
        /// Vrai quand la liste reçue n'a pas pu être vérifiée et que le jeu déjà installé, lui vérifié, est gardé tel quel.
        public bool Refused;
        public Action<string> Status;
        public Action<double> Progress;
        /// Called once the list is known, with the print it gives for the film behind the window ("" when it names none).
        public Action<string> Film;
        public bool WaitForLauncherClosed = true;
        /// Version du paquet installé, pour l'affichage.
        public string Pack = "";
        /// Vrai quand le serveur de mise à jour n'a pas répondu mais qu'une installation existe déjà.
        public bool Offline;

        static readonly JavaScriptSerializer Json = NewJson();

        static JavaScriptSerializer NewJson()
        {
            JavaScriptSerializer j = new JavaScriptSerializer();
            j.MaxJsonLength = int.MaxValue;
            return j;
        }

        static Dictionary<string, object> Obj(object o)
        {
            return o as Dictionary<string, object>;
        }

        static string Str(Dictionary<string, object> o, string key, string otherwise)
        {
            object v;
            return o != null && o.TryGetValue(key, out v) && v != null ? Convert.ToString(v) : otherwise;
        }

        static byte[] Download(string url)
        {
            using (WebClient web = new WebClient())
            {
                web.Headers.Add("User-Agent", "KhoraLauncher/" + Program.VERSION);
                return web.DownloadData(url);
            }
        }

        internal static string Sha256(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
            {
                StringBuilder sb = new StringBuilder();
                foreach (byte b in sha.ComputeHash(data)) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        static string Sha256File(string path)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream f = File.OpenRead(path))
            {
                StringBuilder sb = new StringBuilder();
                foreach (byte b in sha.ComputeHash(f)) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        /// Un chemin de la liste, à l'intérieur du dossier du jeu et nulle part ailleurs.
        static string Inside(string root, string relative)
        {
            string full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
            string rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) throw new Exception("Chemin refusé dans la liste : " + relative);
            return full;
        }

        static Dictionary<string, object> Parse(byte[] body)
        {
            return Obj(Json.DeserializeObject(Encoding.UTF8.GetString(body)));
        }

        /// Le numéro de la liste : la date de sa signature (secondes depuis 1970). Une liste plus ancienne que la
        /// dernière acceptée est refusée, même bien signée : sinon un vieux paquet pourrait être resservi.
        static long Serial(Dictionary<string, object> manifest)
        {
            try { return Convert.ToInt64(manifest.ContainsKey("serial") ? manifest["serial"] : 0); }
            catch (Exception) { return 0; }
        }

        /// Les fichiers du jeu sont-ils tous là, tels que cette liste les décrit ?
        static bool Installed(Dictionary<string, object> manifest)
        {
            try
            {
                ArrayList files = manifest.ContainsKey("files") ? new ArrayList((ICollection) manifest["files"]) : new ArrayList();
                foreach (object o in files)
                {
                    Dictionary<string, object> f = Obj(o);
                    string path = Inside(Program.GameDir, Str(f, "path", ""));
                    if (!File.Exists(path) || Sha256File(path) != Str(f, "sha256", "")) return false;
                }
                return files.Count > 0;
            }
            catch (Exception) { return false; }
        }

        /// Un seul launcher à la fois met le jeu à jour sur ce PC : deux lancés ensemble (un double clic de trop)
        /// écrivaient les mêmes fichiers au même instant, et l'un des deux échouait. Le second attend le premier.
        public void Run()
        {
            using (Mutex one = new Mutex(false, "KhoraLauncherMiseAJour"))
            {
                bool held = false;
                try
                {
                    try { held = one.WaitOne(TimeSpan.FromMinutes(30)); }
                    catch (AbandonedMutexException) { held = true; }
                    RunAlone();
                }
                finally { if (held) one.ReleaseMutex(); }
            }
        }

        void RunAlone()
        {
            Status(Tr.Key("checking"));
            // La dernière liste acceptée, gardée avec sa signature et vérifiée de nouveau à chaque lancement. (La liste
            // manifest.json que gardaient les versions 16 et moins n'était pas signée : elle n'est jamais lue ici.)
            string cached = Path.Combine(Program.GameDir, "manifest.signed");
            Dictionary<string, object> kept = null, manifest = null;
            try
            {
                if (File.Exists(cached))
                {
                    string why;
                    byte[] body = Signed.Open(File.ReadAllBytes(cached), out why);
                    kept = body == null ? null : Parse(body);
                    if (kept == null) Program.Log("Liste gardée sur le disque écartée : " + (why ?? "illisible"));
                }
            }
            catch (Exception e) { Program.Log("Liste gardée sur le disque illisible : " + e.Message); kept = null; }
            bool refused = false;
            byte[] acceptedRaw = null, acceptedBody = null;
            try
            {
                string why = null;
                // (Deux essais : une mise en ligne en cours, un cache du serveur web en retard d'un fichier.)
                for (int attempt = 0; attempt < 2 && manifest == null; attempt++)
                {
                    if (attempt > 0) Thread.Sleep(3000);
                    byte[] raw = Download(Program.BaseUrl + "manifest.signed");
                    byte[] body = Signed.Open(raw, out why);
                    Dictionary<string, object> read = null;
                    try { read = body == null ? null : Parse(body); }
                    catch (Exception) { read = null; }
                    if (body != null && read == null) why = "liste illisible";
                    else if (read != null && Serial(read) < Program.FIRST_SERIAL) why = "liste plus ancienne (" + Serial(read) + ") que ce programme";
                    else if (read != null && kept != null && Serial(read) < Serial(kept)) why = "liste plus ancienne (" + Serial(read) + ") que la dernière acceptée (" + Serial(kept) + ")";
                    else if (read != null)
                    {
                        manifest = read;
                        acceptedRaw = raw;
                        acceptedBody = body;
                    }
                }
                if (manifest == null)
                {
                    refused = true;
                    Program.Log("Mise à jour refusée : " + why);
                }
            }
            catch (Exception e)
            {
                Program.Log("Serveur de mise à jour injoignable : " + e.Message);
                // (Des fichiers de deux paquets, après une mise à jour coupée au mauvais instant : hors ligne, cela ne se joue pas.)
                if (kept == null || !Installed(kept)) throw new Exception(Tr.Key("unreachable", e.Message));
            }
            if (manifest == null)
            {
                // Une liste refusée : rien n'est téléchargé ni remplacé. Le jeu ne reste ouvert que si ce qui est
                // installé est exactement ce que décrit la dernière liste vérifiée.
                if (refused && (kept == null || !Installed(kept))) throw new Exception(Tr.Key("bad_signature"));
                Refused = refused;
                manifest = kept;
                Offline = true;
            }
            Pack = Str(manifest, "pack", "?");
            if (Film != null) Film(Str(manifest, "filmSha256", ""));
            Program.Log("Paquet " + Pack + (Refused ? " (mise à jour refusée, jeu installé gardé)" : Offline ? " (hors ligne)" : ""));

#if !STORE
            // (La variante du Microsoft Store ne se remplace jamais elle-même : c'est le Store qui la met à jour.)
            if (!Offline) SelfUpdate(Obj(manifest.ContainsKey("launcher") ? manifest["launcher"] : null));
#endif
            if (!Directory.Exists(Program.McDir)) throw new Exception(Tr.Key("no_official"));
            // (La description de Fabric est reçue et vérifiée avant qu'un seul fichier du jeu soit remplacé : si elle
            // manque ou ne correspond pas, le paquet d'avant reste entier.)
            byte[] fabric = Offline ? null : FetchFabric(manifest);
            if (!Offline) SyncFiles(manifest);
            InstallFabric(manifest, fabric);
            WriteProfile(manifest);
            WriteServerList(Obj(manifest.ContainsKey("server") ? manifest["server"] : null));
            if (acceptedRaw != null)
            {
                // La liste n'est gardée sur le disque qu'ici, quand tout ce qu'elle nomme est installé : après une mise à
                // jour coupée au milieu, la liste gardée reste celle du paquet d'avant, dont les fichiers sont encore là.
                try
                {
                    string part = cached + ".part" + Process.GetCurrentProcess().Id;
                    File.WriteAllBytes(part, acceptedRaw);
                    if (File.Exists(cached)) File.Delete(cached);
                    File.Move(part, cached);
                    // (La liste seule, en clair : pour qui regarde quel paquet est installé. Elle n'est jamais relue par
                    // ce programme.)
                    File.WriteAllBytes(Path.Combine(Program.GameDir, "manifest.json"), acceptedBody);
                }
                catch (Exception e) { Program.Log("Liste acceptée mais pas gardée sur le disque : " + e.Message); }
            }
            Progress(1.0);
            Status(Tr.Key(Refused ? "bad_signature_play" : Offline ? "offline" : "uptodate"));
        }

#if !STORE
        void SelfUpdate(Dictionary<string, object> launcher)
        {
            if (launcher == null) return;
            int version = Convert.ToInt32(launcher.ContainsKey("version") ? launcher["version"] : 0);
            if (version <= Program.VERSION) return;
            Status(Tr.Key("self_update"));
            byte[] data = Download(Program.BaseUrl + Str(launcher, "file", "KhoraLauncher.exe"));
            string wanted = Str(launcher, "sha256", "");
            // (L'empreinte est obligatoire depuis la version 17 : sans elle le programme reçu était accepté tel quel.)
            if (wanted.Length != 64 || Sha256(data) != wanted) throw new Exception(Tr.Key("bad_self"));
            string exe = Application.ExecutablePath, old = exe + ".old", fresh = exe + ".nouveau";
            // Le nouveau programme est d'abord écrit à côté et relu sur le disque (un antivirus peut le retirer ou le
            // vider à cet instant) ; ce n'est qu'ensuite que les deux noms changent. Jusqu'à la version 16 l'ancien
            // était renommé d'abord : une coupure ou un refus d'écrire à ce moment laissait le joueur sans programme.
            File.WriteAllBytes(fresh, data);
            if (Sha256File(fresh) != wanted)
            {
                try { File.Delete(fresh); } catch (Exception) { }
                throw new Exception(Tr.Key("bad_self"));
            }
            if (File.Exists(old)) File.Delete(old);
            // (Windows laisse renommer un programme en cours d'exécution.)
            File.Move(exe, old);
            try { File.Move(fresh, exe); }
            catch (Exception)
            {
                // (L'ancien revient à sa place : le joueur garde un programme qui démarre.)
                try { if (!File.Exists(exe)) File.Move(old, exe); } catch (Exception) { }
                try { File.Delete(fresh); } catch (Exception) { }
                throw;
            }
            Program.Log("Programme remplacé par la version " + version);
            Process.Start(exe);
            throw new RestartException();
        }
#endif

        void SyncFiles(Dictionary<string, object> manifest)
        {
            ArrayList files = manifest.ContainsKey("files") ? new ArrayList((ICollection) manifest["files"]) : new ArrayList();
            long total = 0, done = 0;
            List<Dictionary<string, object>> wanted = new List<Dictionary<string, object>>();
            HashSet<string> kept = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object o in files)
            {
                Dictionary<string, object> f = Obj(o);
                string path = Inside(Program.GameDir, Str(f, "path", ""));
                kept.Add(path);
                if (File.Exists(path) && Sha256File(path) == Str(f, "sha256", "")) continue;
                wanted.Add(f);
                total += Convert.ToInt64(f.ContainsKey("size") ? f["size"] : 0);
            }
            List<string> received = new List<string>();
            foreach (Dictionary<string, object> f in wanted)
            {
                string relative = Str(f, "path", ""), path = Inside(Program.GameDir, relative);
                Status(Tr.Key("downloading", Path.GetFileName(path)));
                byte[] data = Download(Program.BaseUrl + "files/" + Uri.EscapeUriString(relative));
                if (Sha256(data) != Str(f, "sha256", "")) throw new Exception(Tr.Key("bad_file", relative));
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path + ".part", data);
                received.Add(path);
                done += data.Length;
                Progress(total > 0 ? (double) done / total : 1.0);
                Program.Log("Reçu " + relative + " (" + data.Length + " octets)");
            }
            // (Tous reçus et vérifiés : c'est seulement maintenant qu'ils prennent leur place, l'un après l'autre.)
            foreach (string path in received)
            {
                if (File.Exists(path)) File.Delete(path);
                File.Move(path + ".part", path);
            }
            // Les mods qui ne sont plus dans la liste s'en vont (une ancienne version à côté de la nouvelle empêche le jeu de démarrer).
            string mods = Path.Combine(Program.GameDir, "mods");
            if (Directory.Exists(mods))
            {
                foreach (string jar in Directory.GetFiles(mods, "*.jar"))
                {
                    if (kept.Contains(Path.GetFullPath(jar))) continue;
                    File.Delete(jar);
                    Program.Log("Retiré " + Path.GetFileName(jar));
                }
            }
            // Les morceaux d'une ancienne planète aussi (64 Mo chacune), quand la liste en nomme une.
            string planet = Path.Combine(Program.GameDir, "planete");
            bool named = false;
            foreach (string one in kept) named |= one.StartsWith(planet + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            if (named && Directory.Exists(planet))
            {
                foreach (string piece in Directory.GetFiles(planet, "terre-*"))
                {
                    if (kept.Contains(Path.GetFullPath(piece))) continue;
                    try { File.Delete(piece); Program.Log("Retiré " + Path.GetFileName(piece)); }
                    catch (Exception e) { Program.Log("Ancien morceau de planète gardé (" + e.Message + ")"); }
                }
            }
        }

        byte[] FetchFabric(Dictionary<string, object> manifest)
        {
            if (Str(manifest, "fabricVersionId", "").Length == 0) return null;
            string wanted = Str(manifest, "fabricProfileSha256", "");
            Status(Tr.Key("fabric"));
            byte[] data = Download(Program.BaseUrl + Str(manifest, "fabricProfile", "fabric-profile.json"));
            if (wanted.Length != 64 || Sha256(data) != wanted) throw new Exception(Tr.Key("bad_file", "fabric-profile.json"));
            return data;
        }

        void InstallFabric(Dictionary<string, object> manifest, byte[] fetched)
        {
            if (!Directory.Exists(Program.McDir))
                throw new Exception(Tr.Key("no_official"));
            string id = Str(manifest, "fabricVersionId", "");
            if (id.Length == 0) return;
            string dir = Path.Combine(Path.Combine(Program.McDir, "versions"), id), json = Path.Combine(dir, id + ".json");
            string local = Path.Combine(Program.GameDir, "fabric-profile.json");
            // (Ce fichier dit au launcher officiel quoi télécharger et quoi lancer : son empreinte est dans la liste signée.)
            string wanted = Str(manifest, "fabricProfileSha256", "");
            if (fetched != null) File.WriteAllBytes(local, fetched);
            if (!File.Exists(local)) return;
            if (wanted.Length != 64 || Sha256File(local) != wanted) throw new Exception(Tr.Key("bad_file", "fabric-profile.json"));
            Directory.CreateDirectory(dir);
            File.Copy(local, json, true);
        }

        public static bool LauncherRunning()
        {
            foreach (string name in new string[] { "Minecraft", "MinecraftLauncher" })
            {
                foreach (Process p in Process.GetProcessesByName(name))
                {
                    try
                    {
                        // (Le jeu lui-même s'appelle javaw : seul le launcher porte ces noms.)
                        if (!p.HasExited) return true;
                    }
                    catch (Exception) { }
                }
            }
            return false;
        }

        void WriteProfile(Dictionary<string, object> manifest)
        {
            WriteProfile(manifest, "launcher_profiles.json");
            // (Le launcher du Microsoft Store a tenu un temps ses installations dans un fichier à lui : s'il existe,
            // l'installation y est inscrite de la même façon. Il n'est jamais créé ici.)
            if (File.Exists(Path.Combine(Program.McDir, "launcher_profiles_microsoft_store.json")))
            {
                try { WriteProfile(manifest, "launcher_profiles_microsoft_store.json"); }
                catch (Exception e) { Program.Log("launcher_profiles_microsoft_store.json : " + e.Message); }
            }
        }

        void WriteProfile(Dictionary<string, object> manifest, string name)
        {
            string file = Path.Combine(Program.McDir, name);
            // Le launcher officiel réécrit ce fichier en se fermant : il doit être fermé pendant qu'on y inscrit l'installation.
            bool told = false;
            while (WaitForLauncherClosed && LauncherRunning())
            {
                if (!told) Status(Tr.Key("close_mc"));
                told = true;
                Thread.Sleep(1000);
            }
            Dictionary<string, object> root = null;
            if (File.Exists(file))
            {
                // (The copy of the file as it was before Khôra ever wrote in it: made only when there is none, never
                // overwritten nor removed.)
                string backup = file + ".avant-khora";
                if (!File.Exists(backup)) File.Copy(file, backup);
                root = Obj(Json.DeserializeObject(File.ReadAllText(file, Encoding.UTF8)));
            }
            if (root == null) root = new Dictionary<string, object>();
            Dictionary<string, object> profiles = Obj(root.ContainsKey("profiles") ? root["profiles"] : null);
            if (profiles == null)
            {
                profiles = new Dictionary<string, object>();
                root["profiles"] = profiles;
            }
            Dictionary<string, object> profile = Obj(profiles.ContainsKey("khora") ? profiles["khora"] : null);
            string now = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'");
            bool created = false;
            if (profile == null)
            {
                profile = new Dictionary<string, object>();
                profile["created"] = now;
                // Mémoire donnée au jeu : le tiers de celle de la machine, entre 3 et 8 Go (réglable ensuite dans le launcher officiel).
                long gb = 8;
                try { gb = (long) (new Microsoft.VisualBasic.Devices.ComputerInfo().TotalPhysicalMemory / (1024UL * 1024UL * 1024UL)); }
                catch (Exception) { }
                long xmx = Math.Max(3, Math.Min(8, gb / 3));
                profile["javaArgs"] = "-Xmx" + xmx + "G -Xms1G";
                profiles["khora"] = profile;
                created = true;
            }
            // Another installation of the same name that plays in this very folder is the same one under another
            // identifier: the new one takes its settings (memory, Java), and it is removed, so that the official launcher
            // does not show two that cannot be told apart. An installation under another name, or in another folder,
            // is never touched. The file as it was is kept beside it first.
            List<string> twins = new List<string>();
            foreach (KeyValuePair<string, object> other in profiles)
            {
                Dictionary<string, object> o = Obj(other.Value);
                if (other.Key == "khora" || o == null) continue;
                if (Str(o, "name", "") == "Khôra" && SameFolder(Str(o, "gameDir", ""), Program.GameDir)) twins.Add(other.Key);
            }
            if (twins.Count > 0)
            {
                try
                {
                    string before = file + ".avant-doublon";
                    if (File.Exists(file) && !File.Exists(before)) File.Copy(file, before);
                    twins.Sort(delegate (string a, string b) { return string.CompareOrdinal(Str(Obj(profiles[b]), "lastUsed", ""), Str(Obj(profiles[a]), "lastUsed", "")); });
                    if (created)
                    {
                        Dictionary<string, object> twin = Obj(profiles[twins[0]]);
                        foreach (string key in new string[] { "javaArgs", "javaDir", "resolution", "created" })
                            if (twin.ContainsKey(key) && twin[key] != null) profile[key] = twin[key];
                    }
                    foreach (string key in twins) profiles.Remove(key);
                    Program.Log("Installation en double retirée du launcher officiel (" + twins.Count + "), réglages repris : " + (created ? "oui" : "non"));
                }
                catch (Exception e) { Program.Log("Installation en double laissée : " + e.Message); }
            }
            profile["name"] = "Khôra";
            profile["type"] = "custom";
            profile["gameDir"] = Program.GameDir;
            profile["lastVersionId"] = Str(manifest, "fabricVersionId", "");
            // (Le launcher officiel présente d'abord l'installation jouée en dernier : celle-ci.)
            profile["lastUsed"] = now;
            string icon = Resources.IconDataUri();
            if (icon != null) profile["icon"] = icon;
            // (Écrit à côté puis mis à sa place d'un coup : une coupure à cet instant ne laisse pas un fichier vide.)
            string next = file + ".khora-nouveau";
            File.WriteAllText(next, Json.Serialize(root), new UTF8Encoding(false));
            if (File.Exists(file)) File.Replace(next, file, null); else File.Move(next, file);
            Program.Log("Installation « Khôra » inscrite dans " + file);
        }

        static bool SameFolder(string a, string b)
        {
            try
            {
                if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
                return string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }

        /// La liste des serveurs du jeu (servers.dat, format NBT non compressé), si elle n'existe pas encore.
        void WriteServerList(Dictionary<string, object> server)
        {
            string file = Path.Combine(Program.GameDir, "servers.dat");
            string address = Str(server, "address", "");
            if (File.Exists(file)) return;
            if (address.Length == 0) return;
            using (MemoryStream m = new MemoryStream())
            {
                m.WriteByte(10); NbtString(m, "");                 // compound, sans nom
                m.WriteByte(9); NbtString(m, "servers");           // liste
                m.WriteByte(10); NbtInt(m, 1);                     // de 1 compound
                m.WriteByte(8); NbtString(m, "name"); NbtString(m, Str(server, "name", "Khôra"));
                m.WriteByte(8); NbtString(m, "ip"); NbtString(m, address);
                m.WriteByte(0);                                    // fin du serveur
                m.WriteByte(0);                                    // fin de la racine
                File.WriteAllBytes(file, m.ToArray());
            }
            Program.Log("Serveur " + address + " ajouté à la liste du jeu");
        }

        /// L'ancien nom du serveur dans une liste déjà écrite devient le nouveau. Dans ce format un texte
        /// n'est précédé que de sa propre longueur : remplacer l'étiquette « name » et sa valeur suffit.
        static byte[] NbtName(string value, string tag = "name")
        {
            using (MemoryStream m = new MemoryStream())
            {
                m.WriteByte(8); NbtString(m, tag); NbtString(m, value);
                return m.ToArray();
            }
        }

        static void NbtString(Stream s, string text)
        {
            byte[] b = Encoding.UTF8.GetBytes(text);
            s.WriteByte((byte) (b.Length >> 8));
            s.WriteByte((byte) b.Length);
            s.Write(b, 0, b.Length);
        }

        static void NbtInt(Stream s, int v)
        {
            s.WriteByte((byte) (v >> 24)); s.WriteByte((byte) (v >> 16)); s.WriteByte((byte) (v >> 8)); s.WriteByte((byte) v);
        }

        /// Message à montrer au joueur après l'ouverture (null : rien de particulier).
        public static string Note;

        static string ClassicDir { get { return Path.Combine(Program.GameDir, "launcher-classique"); } }

        /// Lequel des deux launchers officiels est ouvert : le classique de Mojang quand le fichier « utiliser.txt » est là,
        /// sinon celui du Microsoft Store (et le classique s'il ne paraît pas). Le joueur le choisit dans la fenêtre : le
        /// launcher du Store peut s'ouvrir sous un autre compte que celui qui possède le jeu, ce que ce programme ne voit pas.
        public static bool Classic
        {
            get { try { return Program.GameDir != null && File.Exists(Path.Combine(ClassicDir, "utiliser.txt")); } catch (Exception) { return false; } }
            set
            {
                string flag = Path.Combine(ClassicDir, "utiliser.txt");
                if (value)
                {
                    Directory.CreateDirectory(ClassicDir);
                    File.WriteAllText(flag, "Launcher Minecraft classique choisi dans la fenêtre de Khôra le " + DateTime.Now.ToString("yyyy-MM-dd HH:mm")
                        + ".\r\nSupprimer ce fichier pour revenir au launcher du Microsoft Store.\r\n");
                }
                else if (File.Exists(flag)) File.Delete(flag);
                Program.Log("Launcher Minecraft choisi : " + (value ? "classique" : "Microsoft Store"));
            }
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        struct WinTrustFileInfo
        {
            public uint cbStruct;
            public string pcwszFilePath;
            public IntPtr hFile;
            public IntPtr pgKnownSubject;
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct WinTrustData
        {
            public uint cbStruct;
            public IntPtr pPolicyCallbackData, pSIPClientData;
            public uint dwUIChoice, fdwRevocationChecks, dwUnionChoice;
            public IntPtr pFile;
            public uint dwStateAction;
            public IntPtr hWVTStateData, pwszURLReference;
            public uint dwProvFlags, dwUIContext;
            public IntPtr pSignatureSettings;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern IntPtr LoadLibraryW(string path);

        /// (wintrust.dll est chargée d'abord par son chemin complet dans le dossier de Windows : sans cela un fichier du
        /// même nom posé à côté du programme serait pris à sa place.)
        static readonly IntPtr Wintrust = LoadLibraryW(Path.Combine(Environment.SystemDirectory, "wintrust.dll"));

        [System.Runtime.InteropServices.DllImport("wintrust.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref WinTrustData data);

        /// Le fichier porte-t-il une signature Windows valide, au nom de Mojang ?
        static bool SignedByMojang(string path)
        {
            GC.KeepAlive(Wintrust);
            try
            {
                WinTrustFileInfo file = new WinTrustFileInfo();
                file.cbStruct = (uint) System.Runtime.InteropServices.Marshal.SizeOf(typeof(WinTrustFileInfo));
                file.pcwszFilePath = path;
                IntPtr filePtr = System.Runtime.InteropServices.Marshal.AllocHGlobal(System.Runtime.InteropServices.Marshal.SizeOf(typeof(WinTrustFileInfo)));
                try
                {
                    System.Runtime.InteropServices.Marshal.StructureToPtr(file, filePtr, false);
                    WinTrustData data = new WinTrustData();
                    data.cbStruct = (uint) System.Runtime.InteropServices.Marshal.SizeOf(typeof(WinTrustData));
                    data.dwUIChoice = 2;          // aucune fenêtre
                    data.fdwRevocationChecks = 0; // pas de vérification en ligne
                    data.dwUnionChoice = 1;       // un fichier
                    data.pFile = filePtr;
                    Guid action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
                    if (WinVerifyTrust(IntPtr.Zero, ref action, ref data) != 0) return false;
                }
                finally { System.Runtime.InteropServices.Marshal.FreeHGlobal(filePtr); }
                string subject = System.Security.Cryptography.X509Certificates.X509Certificate.CreateFromSignedFile(path).Subject;
                return subject.Contains("O=Mojang AB") || subject.Contains("O=Microsoft Corporation");
            }
            catch (Exception e)
            {
                Program.Log("Signature de " + path + " : " + e.Message);
                return false;
            }
        }

        /// Le launcher Minecraft classique de Mojang (celui qui ne passe pas par le Microsoft Store) : déjà
        /// installé sur le PC, sinon téléchargé une fois chez Mojang dans le dossier de Khôra.
        static string ClassicLauncher()
        {
            foreach (string installed in new string[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Minecraft Launcher\MinecraftLauncher.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Minecraft Launcher\MinecraftLauncher.exe"),
            })
            {
                if (File.Exists(installed)) return installed;
            }
            string own = Path.Combine(ClassicDir, "Minecraft.exe");
            if (File.Exists(own) && SignedByMojang(own)) return own;
#if STORE
            // (Variante du Microsoft Store : elle n'installe le logiciel de personne d'autre, règle 10.2.3 du Store.)
            return null;
#else
            try
            {
                Directory.CreateDirectory(ClassicDir);
                System.Net.ServicePointManager.SecurityProtocol = (System.Net.SecurityProtocolType) 3072; // TLS 1.2
                byte[] data = Download("https://launcher.mojang.com/download/Minecraft.exe");
                if (data.Length < 1000000) throw new Exception("fichier trop petit (" + data.Length + " octets)");
                string fresh = own + ".recu";
                File.WriteAllBytes(fresh, data);
                if (!SignedByMojang(fresh))
                {
                    File.Delete(fresh);
                    throw new Exception("le fichier reçu n'est pas signé par Mojang");
                }
                if (File.Exists(own)) File.Delete(own);
                File.Move(fresh, own);
                Program.Log("Launcher Minecraft classique téléchargé chez Mojang : " + own);
                return own;
            }
            catch (Exception e)
            {
                Program.Log("Launcher Minecraft classique : " + e.Message);
                return null;
            }
#endif
        }

#if STORE
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int GetPackagesByPackageFamily(string family, ref uint count, IntPtr names, ref uint length, IntPtr buffer);

        /// Le launcher Minecraft du Microsoft Store est installé pour cet utilisateur.
        public static bool StoreLauncherInstalled()
        {
            try
            {
                uint count = 0, length = 0;
                GetPackagesByPackageFamily("Microsoft.4297127D64EC6_8wekyb3d8bbwe", ref count, IntPtr.Zero, ref length, IntPtr.Zero);
                return count > 0;
            }
            catch (Exception e) { Program.Log("Launcher du Microsoft Store : " + e.Message); return false; }
        }

        public static bool ClassicInstalled() { return Program.GameDir != null && ClassicLauncher() != null; }

        /// Retire tout ce que cette application a posé sur le PC. Le dossier du jeu va à la Corbeille (il contient les
        /// captures du joueur) ; puis l'installation « Khôra » sort du launcher officiel, et la description de Fabric
        /// avec elle si aucune autre installation ne s'en sert.
        public static void RemoveAll()
        {
            string dir = Path.GetFullPath(Program.GameDir).TrimEnd('\\');
            if (!string.Equals(Path.GetFileName(dir), "khora", StringComparison.OrdinalIgnoreCase)) throw new Exception(dir);
            if (LauncherRunning()) throw new Exception("Minecraft Launcher");
            Program.CloseLog();
            if (Directory.Exists(dir))
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(dir, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin, Microsoft.VisualBasic.FileIO.UICancelOption.ThrowException);
                if (Directory.Exists(dir)) throw new Exception(dir);
            }
            List<string> versions = new List<string>(), used = new List<string>();
            foreach (string name in new string[] { "launcher_profiles.json", "launcher_profiles_microsoft_store.json" })
            {
                string file = Path.Combine(Program.McDir, name);
                if (!File.Exists(file)) continue;
                Dictionary<string, object> root = Obj(Json.DeserializeObject(File.ReadAllText(file, Encoding.UTF8)));
                Dictionary<string, object> profiles = root == null ? null : Obj(root.ContainsKey("profiles") ? root["profiles"] : null);
                if (profiles == null) continue;
                if (profiles.ContainsKey("khora"))
                {
                    versions.Add(Str(Obj(profiles["khora"]), "lastVersionId", ""));
                    profiles.Remove("khora");
                    string next = file + ".khora-nouveau";
                    File.WriteAllText(next, Json.Serialize(root), new UTF8Encoding(false));
                    File.Replace(next, file, null);
                }
                foreach (object other in profiles.Values) if (Obj(other) != null) used.Add(Str(Obj(other), "lastVersionId", ""));
            }
            // (La copie faite avant la première écriture de Khôra dans ce fichier : elle ne sert plus à rien.)
            foreach (string name in new string[] { "launcher_profiles.json", "launcher_profiles_microsoft_store.json" })
            {
                string backup = Path.Combine(Program.McDir, name + ".avant-khora");
                try { if (File.Exists(backup)) File.Delete(backup); }
                catch (Exception e) { Program.Log(backup + " : " + e.Message); }
            }
            foreach (string version in versions)
            {
                if (!version.StartsWith("fabric-loader-") || version.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || used.Contains(version)) continue;
                string folder = Path.Combine(Path.Combine(Program.McDir, "versions"), version);
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }
#endif

        static bool WaitForLauncher(int seconds)
        {
            for (int i = 0; i < seconds * 2; i++)
            {
                Thread.Sleep(500);
                if (LauncherRunning()) return true;
            }
            return false;
        }

        /// Ouvre le launcher officiel : celui du Microsoft Store ; s'il ne vient pas, le launcher classique de Mojang.
        ///
        /// Version 3 (2026-11-22). Le launcher du Store est démarré par un service de Windows (« Gaming Services »).
        /// Quand ce service se bloque, Windows répond « le jeu est déjà lancé », erreur 0x800705b4, et rien ne
        /// s'ouvre jusqu'au redémarrage du PC : aucun programme n'est resté ouvert, il n'y a rien à fermer.
        /// Le launcher classique de Mojang ne passe pas par ce service. Dès que le launcher du Store a manqué
        /// une fois à l'appel, c'est le classique qui est ouvert, cette fois et les suivantes (fichier
        /// « utiliser.txt » dans le dossier launcher-classique : le supprimer pour revenir au launcher du Store).
        public static bool OpenOfficialLauncher()
        {
            Note = null;
            if (LauncherRunning()) return true;
            bool store = File.Exists(@"C:\XboxGames\Minecraft Launcher\Content\Minecraft.exe");
            string flag = Path.Combine(ClassicDir, "utiliser.txt");
            bool firstTime = false;
#if STORE
            // (Sans ce launcher sur le PC, Windows ouvrirait le dossier « Documents » à sa place.)
            if (StoreLauncherInstalled() && (!File.Exists(flag) || !ClassicInstalled()))
#else
            if (!File.Exists(flag))
#endif
            {
                try
                {
                    Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), @"shell:AppsFolder\Microsoft.4297127D64EC6_8wekyb3d8bbwe!Minecraft");
                    // (explorer ne dit pas si l'application existe ni si elle a démarré : on regarde si le launcher apparaît.)
                    if (WaitForLauncher(store ? 25 : 8)) return true;
                    Program.Log("Launcher du Microsoft Store demandé, pas apparu" + (store ? " en 25 s (service de jeux de Windows bloqué ?)." : "."));
                }
                catch (Exception e) { Program.Log("Microsoft Store : " + e.Message); }
                firstTime = true;
            }
            string classic = ClassicLauncher();
            if (classic == null) return false;
            try
            {
                ProcessStartInfo start = new ProcessStartInfo(classic);
                start.WorkingDirectory = Path.GetDirectoryName(classic);
                Process.Start(start);
                if (!WaitForLauncher(40))
                {
                    Program.Log("Launcher classique démarré (" + classic + "), pas apparu en 40 s.");
                    return false;
                }
                if (firstTime)
                {
                    try
                    {
                        Directory.CreateDirectory(ClassicDir);
                        File.WriteAllText(flag, "Le launcher Minecraft du Microsoft Store n'a pas démarré le " + DateTime.Now.ToString("yyyy-MM-dd HH:mm")
                            + " : Khôra ouvre le launcher classique de Mojang.\r\nSupprimer ce fichier pour revenir au launcher du Microsoft Store.\r\n");
                    }
                    catch (Exception e) { Program.Log(flag + " : " + e.Message); }
                    if (store) Note = Tr.Key("store_note");
                }
                Program.Log("Launcher classique ouvert : " + classic);
                return true;
            }
            catch (Exception e)
            {
                Program.Log(classic + " : " + e.Message);
                return false;
            }
        }
    }

    static class Resources
    {
        public static Image Icon()
        {
            try
            {
                Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("icon.png");
                return s == null ? null : Image.FromStream(s);
            }
            catch (Exception) { return null; }
        }

        public static Image Picture(string name)
        {
            try
            {
                Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
                return s == null ? null : Image.FromStream(s);
            }
            catch (Exception) { return null; }
        }

        public static string IconDataUri()
        {
            try
            {
                using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("icon.png"))
                {
                    if (s == null) return null;
                    byte[] b = new byte[s.Length];
                    int got = 0;
                    while (got < b.Length) got += s.Read(b, got, b.Length - got);
                    return "data:image/png;base64," + Convert.ToBase64String(b);
                }
            }
            catch (Exception) { return null; }
        }
    }

    /// The film behind the window: the planet turning, filmed in the game (fond.mp4, downloaded once into the folder of
    /// the game). Windows itself reads it (the player of WPF, used here as a reader only: each picture of the film is
    /// drawn into a picture this window then paints, under its words). Anything that goes wrong, a Windows without the
    /// reader of films, a file cut short: no film, and the still picture stays.
    class Film
    {
        readonly System.Windows.Media.MediaPlayer player = new System.Windows.Media.MediaPlayer();
        readonly System.Windows.Media.Imaging.RenderTargetBitmap target;
        readonly byte[] pixels;
        readonly Bitmap frame;
        readonly int width, height;
        public bool Opened, Failed;
        public string Why = "";

        public Film(string path, int width, int height)
        {
            this.width = width;
            this.height = height;
            target = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            pixels = new byte[width * height * 4];
            frame = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            player.IsMuted = true;
            player.MediaOpened += delegate { Opened = true; };
            player.MediaFailed += delegate(object sender, System.Windows.Media.ExceptionEventArgs e) { Failed = true; Why = e.ErrorException == null ? "" : e.ErrorException.Message; };
            player.MediaEnded += delegate { player.Position = TimeSpan.Zero; player.Play(); };
            player.Open(new Uri(path));
            player.Play();
        }

        /// The picture of the film now, or null (not open yet, or it cannot be read).
        public Bitmap Frame()
        {
            if (!Opened || Failed) return null;
            System.Windows.Media.DrawingVisual visual = new System.Windows.Media.DrawingVisual();
            using (System.Windows.Media.DrawingContext context = visual.RenderOpen())
                context.DrawVideo(player, new System.Windows.Rect(0, 0, width, height));
            target.Render(visual);
            target.CopyPixels(pixels, width * 4, 0);
            System.Drawing.Imaging.BitmapData data = frame.LockBits(new Rectangle(0, 0, width, height), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            System.Runtime.InteropServices.Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
            frame.UnlockBits(data);
            return frame;
        }

        public string At()
        {
            long sum = 0;
            for (int n = 0; n < pixels.Length; n += 997) sum += pixels[n];
            try { return "picture " + sum + ", " + player.Position.TotalSeconds.ToString("0.0") + " s of " + (player.NaturalDuration.HasTimeSpan ? player.NaturalDuration.TimeSpan.TotalSeconds.ToString("0") : "?") + ", " + player.NaturalVideoWidth + " x " + player.NaturalVideoHeight; }
            catch (Exception e) { return e.Message; }
        }

        public void Close()
        {
            try { player.Close(); }
            catch (Exception) { }
        }
    }

    class MainForm : Form
    {
        // The film behind it all (see Film), since when it has been showing, and whether it could not be had.
        object film;
        int ticks;
        DateTime filmSince = DateTime.MinValue;
        bool noFilm;

        // What the window says (drawn by hand: see OnPaint).
        string status = "", pack = "";
        double progress;
        bool ready, failed, overPlay, overClose, downPlay;
        readonly Image background = Resources.Picture("background.jpg"), logo = Resources.Icon();
        readonly System.Windows.Forms.Timer clock = new System.Windows.Forms.Timer();
        readonly DateTime began = DateTime.UtcNow;
        readonly float[] stars = new float[60 * 3];
        Point grabbed;
        bool dragging;

        static readonly Color Gold = Color.FromArgb(255, 210, 87), Ember = Color.FromArgb(255, 159, 28), Ink = Color.FromArgb(8, 10, 15);
        const int W = 780, H = 440;
        static readonly Rectangle PlayBox = new Rectangle(W - 236, H - 92, 196, 52), CloseBox = new Rectangle(W - 46, 10, 34, 30);

        // The language of the game (asked 2026-12-02: "a little section to choose the language, and the first time a
        // little window over it that asks the question, so that one does not play having forgotten it" ; ten languages
        // since 2026-12-07). Kept in launcher_lang.txt beside the game, and written into its options.txt (the game then
        // shows everything in it: the Universe and its voice, the names of the characters, the signs, its own words).
        /// The one setting of the window, under the bar: which official launcher is opened (a click changes it).
        static readonly Rectangle McBox = new Rectangle(40, H - 40, W - 300, 20);
        bool classic = Updater.Classic, overMc;
#if STORE
        // (Le choix n'a de sens que si les deux launchers officiels sont sur le PC.)
        readonly bool McShown = Updater.StoreLauncherInstalled() && Updater.ClassicInstalled();
#else
        const bool McShown = true;
#endif
        static readonly Rectangle LangBox = new Rectangle(W - 46 - 10 - 92, 12, 92, 26);
        /// The choice: ten buttons, two by two, in a panel over everything.
        static readonly RectangleF Panel = new RectangleF(W / 2 - 230, H / 2 - 168, 460, 336);
        static Rectangle Ask(int n)
        {
            return new Rectangle(W / 2 - 205 + n % 2 * 215, (int) Panel.Y + 74 + n / 2 * 50, 195, 40);
        }
#if STORE
        /// Le panneau de la variante Store : 0 aucun, 1 Minecraft absent, 2 launcher jamais ouvert, 3 retirer ?, 4 retiré, 5 échec.
        int box;
        bool overRemove;
        /// Les deux liens du bas (règlement, conditions), placés au dessin ; -1 aucun survolé.
        RectangleF[] footLinks = new RectangleF[0];
        int overFoot = -1;
        static readonly string[] FootPages = { "https://playkhora.com/reglement/", "https://playkhora.com/conditions/" };
        int FootAt(Point at)
        {
            if (box != 0 || asking) return -1;
            for (int n = 0; n < footLinks.Length; n++) if (footLinks[n].Contains(at)) return n;
            return -1;
        }
        int overBox = -1;
        string boxError = "";
        static readonly Rectangle RemoveBox = new Rectangle(W - 256, H - 34, 236, 20);
        static readonly RectangleF BoxPanel = new RectangleF(W / 2 - 270, 72, 540, 316);
        static readonly string[] BoxTitle = { "", "w_title", "w_title", "r_title", "d_title", "f_title" }, BoxText = { "", "w_text", "w_open", "r_text", "d_text", "f_text" };
        static readonly string[][] BoxButtons = { new string[0], new string[] { "b_site", "b_retry" }, new string[] { "b_open", "b_retry" },
            new string[] { "b_cancel", "b_remove" }, new string[] { "b_close" }, new string[] { "b_close" } };

        static RectangleF BoxButton(int n, int of)
        {
            float wide = 220, gap = 16, all = of * wide + (of - 1) * gap;
            return new RectangleF(BoxPanel.X + (BoxPanel.Width - all) / 2 + n * (wide + gap), BoxPanel.Bottom - 64, wide, 42);
        }

        int BoxAt(Point at)
        {
            for (int n = 0; n < BoxButtons[box].Length; n++) if (BoxButton(n, BoxButtons[box].Length).Contains(at)) return n;
            return -1;
        }

        bool CanRemove { get { return (ready || failed) && box == 0 && !asking; } }

        public void BoxForShot(int n) { box = n; ready = n == 0; status = ""; asking = closable = false; boxError = @"C:\Users\Joueur\Khora"; }

        void BoxClick(string what)
        {
            Invalidate();
            if (what == "b_site") OpenPage("https://www.minecraft.net/download");
            else if (what == "b_open") { Thread t = new Thread(delegate() { Updater.OpenOfficialLauncher(); }); t.IsBackground = true; t.Start(); }
            else if (what == "b_retry")
            {
                box = 0; failed = ready = false; progress = 0; status = "";
                Thread t = new Thread(Work); t.IsBackground = true; t.Start();
            }
            else if (what == "b_cancel") box = 0;
            else if (what == "b_close") { if (box == 4) Close(); else box = 0; }
            else if (what == "b_remove")
            {
                ready = false;
                try
                {
                    if (film != null) { CloseFilm(); film = null; noFilm = true; }
                    Updater.RemoveAll();
                    box = 4;
                }
                catch (Exception e) { boxError = e.Message; failed = true; box = 5; }
            }
        }

        static void OpenPage(string address)
        {
            try { Process.Start(address); }
            catch (Exception e) { Program.Log(address + " : " + e.Message); }
        }

        /// En bas à gauche : « produit non officiel » puis les liens du règlement et des conditions (règles 10.1.3 et 11.12 du Store).
        void PaintFoot(Graphics g)
        {
            string head = Tr.T("unofficial"), rules = Tr.T("l_rules"), terms = Tr.T("l_terms"), dot = "   ·   ";
            string line = head + dot + rules + dot + terms;
            int at1 = head.Length + dot.Length, at2 = at1 + rules.Length + dot.Length;
            RectangleF area = new RectangleF(40, H - 34, 486, 20);
            using (StringFormat side = new StringFormat(StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces | (Tr.Rtl ? StringFormatFlags.DirectionRightToLeft : 0)))
            using (Font plain = new Font(Tr.Family(Tr.Lang, false), 8f))
            using (SolidBrush dim = new SolidBrush(Color.FromArgb(130, 226, 230, 238)))
            using (SolidBrush lit = new SolidBrush(Color.FromArgb(240, 226, 230, 238)))
            {
                side.SetMeasurableCharacterRanges(new CharacterRange[] { new CharacterRange(at1, rules.Length), new CharacterRange(at2, terms.Length) });
                Region[] spots = g.MeasureCharacterRanges(line, plain, area, side);
                RectangleF[] links = new RectangleF[spots.Length];
                for (int n = 0; n < spots.Length; n++) { links[n] = spots[n].GetBounds(g); links[n].Inflate(3, 3); spots[n].Dispose(); }
                footLinks = links;
                g.DrawString(line, plain, dim, area, side);
                // (Le lien survolé : redessiné plus clair, et souligné.)
                if (overFoot >= 0 && overFoot < links.Length)
                {
                    RectangleF r = links[overFoot];
                    g.SetClip(r);
                    g.DrawString(line, plain, lit, area, side);
                    g.ResetClip();
                    using (Pen pen = new Pen(Color.FromArgb(200, 226, 230, 238))) g.DrawLine(pen, r.Left + 3, r.Bottom - 3, r.Right - 3, r.Bottom - 3);
                }
            }
        }

        void PaintBox(Graphics g)
        {
            if (CanRemove)
                using (Font note = new Font(Tr.Family(Tr.Lang, false), 8.5f, overRemove ? FontStyle.Underline : FontStyle.Regular))
                using (SolidBrush dim = new SolidBrush(Color.FromArgb(overRemove ? 235 : 150, 226, 230, 238)))
                using (StringFormat middle = new StringFormat(Tr.Rtl ? StringFormatFlags.DirectionRightToLeft : 0) { Alignment = StringAlignment.Center })
                    g.DrawString(Tr.T("remove"), note, dim, RemoveBox, middle);
            if (box == 0 && !asking) PaintFoot(g);
            if (box == 0) return;
            using (SolidBrush veil = new SolidBrush(Color.FromArgb(190, Ink))) g.FillRectangle(veil, 0, 0, W, H);
            using (System.Drawing.Drawing2D.GraphicsPath path = Rounded(BoxPanel, 14f))
            using (SolidBrush back = new SolidBrush(Color.FromArgb(248, 16, 19, 27)))
            using (Pen rim = new Pen(Color.FromArgb(120, Gold))) { g.FillPath(back, path); g.DrawPath(rim, path); }
            StringFormatFlags way = Tr.Rtl ? StringFormatFlags.DirectionRightToLeft : 0;
            using (StringFormat side = new StringFormat(way))
            using (SolidBrush white = new SolidBrush(Color.FromArgb(244, 246, 250)))
            using (Font big = new Font(Tr.Family(Tr.Lang, true), 16f))
            using (Font plain = new Font(Tr.Family(Tr.Lang, false), 10.5f))
            {
                g.DrawString(Tr.T(BoxTitle[box]), big, white, new RectangleF(BoxPanel.X + 32, BoxPanel.Y + 24, BoxPanel.Width - 64, 36), side);
                using (SolidBrush soft = new SolidBrush(Color.FromArgb(206, 212, 224)))
                    g.DrawString(box == 3 ? Tr.T(BoxText[box], Program.GameDir) : box == 5 ? Tr.T(BoxText[box], boxError) : Tr.T(BoxText[box]), plain, soft,
                        new RectangleF(BoxPanel.X + 32, BoxPanel.Y + 70, BoxPanel.Width - 64, BoxPanel.Height - 142), side);
            }
            string[] names = BoxButtons[box];
            for (int n = 0; n < names.Length; n++)
            {
                RectangleF b = BoxButton(n, names.Length);
                // (Le bouton mis en avant : le premier ; pour retirer, c'est « Annuler ».)
                bool main = n == 0, over = n == overBox;
                using (System.Drawing.Drawing2D.GraphicsPath path = Rounded(b, 10f))
                using (System.Drawing.Drawing2D.LinearGradientBrush fill = new System.Drawing.Drawing2D.LinearGradientBrush(b, Gold, Ember, 90f))
                using (SolidBrush dim = new SolidBrush(Color.FromArgb(over ? 80 : 44, 255, 255, 255)))
                using (Pen rim = new Pen(Color.FromArgb(over ? 255 : 0, 255, 255, 255), 1.4f)) { g.FillPath(main ? (Brush) fill : dim, path); g.DrawPath(rim, path); }
                using (Font bold = new Font(Tr.Family(Tr.Lang, false), 11f, FontStyle.Bold))
                using (SolidBrush ink = new SolidBrush(main ? Color.FromArgb(34, 22, 4) : Color.FromArgb(240, 255, 255, 255)))
                using (StringFormat centre = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(Tr.T(names[n]), bold, ink, b, centre);
            }
        }
#endif
        string lang;
        /// Asking: the choice is shown ; closable: opened from its button (a click beside it or Esc closes it).
        bool asking, closable, overLang;
        int overAsk = -1;

        static string LangFile { get { return Path.Combine(Program.GameDir, "launcher_lang.txt"); } }

        void LoadLang()
        {
            bool had = false;
            try { if (File.Exists(LangFile)) { lang = File.ReadAllText(LangFile).Trim(); had = true; } }
            catch (Exception) { }
            // (Changed since in the options of the game: the launcher follows it, so that it speaks as the game does.)
            try
            {
                string options = Path.Combine(Program.GameDir, "options.txt");
                if (had && File.Exists(options))
                    foreach (string line in File.ReadAllLines(options))
                        if (line.StartsWith("lang:"))
                        {
                            string game = Tr.Match(line.Substring(5));
                            if (game != null && game != lang)
                            {
                                Program.Log("langue changée dans le jeu : " + lang + " -> " + game);
                                lang = game;
                                File.WriteAllText(LangFile, game);
                            }
                        }
            }
            catch (Exception) { }
            if (Array.IndexOf(Tr.Codes, lang) < 0) { lang = "fr_fr"; asking = true; }
            Tr.Set(lang);
        }

        void ChooseLang(string chosen)
        {
            lang = chosen;
            Tr.Set(chosen);
            asking = false;
            closable = false;
            try
            {
                File.WriteAllText(LangFile, chosen);
                // The game reads its language from options.txt: the line is put there (the rest of the file is kept).
                string options = Path.Combine(Program.GameDir, "options.txt");
                List<string> lines = File.Exists(options) ? new List<string>(File.ReadAllLines(options)) : new List<string>();
                bool found = false;
                for (int n = 0; n < lines.Count; n++) if (lines[n].StartsWith("lang:")) { lines[n] = "lang:" + chosen; found = true; }
                if (!found) lines.Add("lang:" + chosen);
                File.WriteAllLines(options, lines.ToArray());
                Program.Log("langue choisie : " + chosen);
            }
            catch (Exception e) { Program.Log("langue : " + e.Message); }
            Invalidate();
        }

        public MainForm() : this(0) { }

        // (preview: 1, as it looks while it works ; 2, ready. Nothing is then downloaded: see --shot.)
        public MainForm(int preview)
        {
            if (preview == 1) { status = Tr.Key("downloading", "khora-2026.12.07.jar"); pack = "2026.12.07"; progress = 0.62; }
            if (preview >= 2) { status = Tr.Key("uptodate"); pack = "2026.12.07"; progress = 1.0; ready = true; }
            Text = "Khôra";
            if (preview == 0) LoadLang(); else lang = Tr.Codes[Tr.Lang];
            if (preview == 3) asking = true;
            if (preview == 4) asking = closable = true;
            ClientSize = new Size(W, H);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Ink;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            try { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch (Exception) { }
            Random random = new Random(7);
            for (int n = 0; n < stars.Length; n += 3)
            {
                stars[n] = (float) random.NextDouble();
                stars[n + 1] = (float) random.NextDouble() * 0.7f;
                stars[n + 2] = (float) random.NextDouble() * 6.28f;
            }
            clock.Interval = 33;
            clock.Tick += delegate
            {
                Invalidate();
                // (Said in the log for the first quarter of a minute: whether the film behind the window plays.)
                ticks++;
                if (ticks % 90 == 0 && ticks <= 450) Program.Log("film du fond : " + (film == null ? "aucun" + (noFilm ? " (abandonné) " : " ") + filmError : FilmFlags() + (noFilm ? " ; abandonné " + filmError : "")));
            };
            clock.Start();
            KeyPreview = true;
            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Escape && asking && closable) { asking = closable = false; Invalidate(); }
                else if (e.KeyCode == Keys.Escape) Close();
                #if STORE
                if (box > 0) return;
#endif
                if (e.KeyCode == Keys.Enter && ready && !asking) Play();
            };
            if (preview == 0) Shown += delegate
            {
                Thread worker = new Thread(Work);
                worker.IsBackground = true;
                worker.Start();
            };
        }

        /// The film is in the folder of the game, or is downloaded there (once: 12 MB), then played. Only the film the
        /// signed list names (by its print) is ever given to the player of Windows: a file put on the update server by
        /// someone else is downloaded, found different, and removed. A list that names no film: no film.
        void FetchFilm(string wanted)
        {
            try
            {
                string path = Path.Combine(Program.GameDir, "launcher_fond.mp4");
                try { File.Delete(path + ".next"); } catch (Exception) { }
                if (wanted == null || wanted.Length != 64) return;
                if (File.Exists(path) && Updater.Sha256(File.ReadAllBytes(path)) == wanted)
                {
                    Ui(delegate { StartFilm(path); });
                    return;
                }
                string part = path + ".part";
                using (WebClient web = new WebClient())
                {
                    web.Headers.Add("User-Agent", "KhoraLauncher/" + Program.VERSION);
                    web.DownloadFile(Program.BaseUrl + "fond.mp4", part);
                }
                if (Updater.Sha256(File.ReadAllBytes(part)) != wanted)
                {
                    File.Delete(part);
                    Program.Log("film du fond : celui du serveur n'est pas celui de la liste, il n'est pas lu");
                    return;
                }
                if (File.Exists(path)) File.Delete(path);
                File.Move(part, path);
                Ui(delegate { StartFilm(path); });
            }
            catch (Exception e)
            {
                Program.Log("film du fond : " + e.Message);
            }
        }

        public void StartFilm(string path)
        {
            if (film != null || noFilm) return;
            try
            {
                film = MakeFilm(path);
                Program.Log("film du fond : " + path + ", " + new FileInfo(path).Length + " octets");
            }
            catch (Exception e)
            {
                noFilm = true;
                filmError = e.ToString();
                Program.Log("film du fond illisible : " + e.Message);
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        void CloseFilm()
        {
            ((Film) film).Close();
        }

        public string FilmState()
        {
            // (For the picture of --shot: the film as if it had been showing for a while.)
            filmSince = DateTime.UtcNow.AddSeconds(-5);
            return film == null ? "no film (" + filmError + ")" : FilmFlags() + " ; shown since " + filmSince + " ; given up " + noFilm + " ; " + filmError;
        }

        string filmError = "";

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        string FilmFlags()
        {
            Film f = (Film) film;
            return "opened " + f.Opened + ", failed " + f.Failed + " " + f.Why + ", at " + f.At();
        }

        // (Apart, so that a Windows without what reads films fails here, where it is caught, and not in the window itself.)
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static object MakeFilm(string path)
        {
            return new Film(path, W, H);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        Bitmap FilmFrame()
        {
            Film f = (Film) film;
            if (f.Failed) { noFilm = true; return null; }
            return f.Frame();
        }

        // (No frame: the window is moved by its picture, and has a shadow of its own.)
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams p = base.CreateParams;
                p.ClassStyle |= 0x00020000;
                return p;
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging)
            {
                Point now = PointToScreen(e.Location);
                Location = new Point(now.X - grabbed.X, now.Y - grabbed.Y);
                return;
            }
            bool play = ready && !asking && PlayBox.Contains(e.Location), close = CloseBox.Contains(e.Location);
            int ask = -1;
            for (int n = 0; n < Tr.Codes.Length && asking; n++) if (Ask(n).Contains(e.Location)) ask = n;
            bool pill = !asking && LangBox.Contains(e.Location);
            bool mc = !asking && McShown && McBox.Contains(e.Location);
#if STORE
            int hit = box > 0 && !asking ? BoxAt(e.Location) : -1;
            bool remove = CanRemove && RemoveBox.Contains(e.Location);
            int foot = FootAt(e.Location);
            if (box > 0) play = mc = false;
            if (hit != overBox || remove != overRemove || foot != overFoot)
            {
                overBox = hit; overRemove = remove; overFoot = foot;
                Cursor = hit >= 0 || remove || foot >= 0 ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
#endif
            if (play != overPlay || close != overClose || ask != overAsk || pill != overLang || mc != overMc)
            {
                overMc = mc;
                overPlay = play;
                overClose = close;
                overAsk = ask;
                overLang = pill;
                Cursor = play || close || ask >= 0 || pill || mc ? Cursors.Hand : Cursors.Default;
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (CloseBox.Contains(e.Location)) { Close(); return; }
            if (asking)
            {
                for (int n = 0; n < Tr.Codes.Length; n++) if (Ask(n).Contains(e.Location)) { ChooseLang(Tr.Codes[n]); return; }
                if (closable && !Panel.Contains(e.Location)) { asking = closable = false; Invalidate(); }
                return;
            }
#if STORE
            if (box > 0 && !LangBox.Contains(e.Location))
            {
                int hit = BoxAt(e.Location);
                if (hit >= 0) BoxClick(BoxButtons[box][hit]);
                return;
            }
            if (CanRemove && RemoveBox.Contains(e.Location)) { box = 3; overRemove = false; Invalidate(); return; }
            int page = FootAt(e.Location);
            if (page >= 0) { OpenPage(FootPages[page]); return; }
#endif
            if (LangBox.Contains(e.Location))
            {
                asking = closable = true;
                overLang = false;
                Invalidate();
                return;
            }
            if (McBox.Contains(e.Location) && McShown)
            {
                try { Updater.Classic = !classic; }
                catch (Exception error) { Program.Log("Choix du launcher Minecraft : " + error.Message); }
                classic = Updater.Classic;
                Invalidate();
                return;
            }
            if (ready && PlayBox.Contains(e.Location)) { downPlay = true; return; }
            dragging = true;
            grabbed = e.Location;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            dragging = false;
            if (downPlay && ready && PlayBox.Contains(e.Location)) Play();
            downPlay = false;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            overPlay = overClose = overMc = false;
            Cursor = Cursors.Default;
        }

        static System.Drawing.Drawing2D.GraphicsPath Rounded(RectangleF r, float radius)
        {
            System.Drawing.Drawing2D.GraphicsPath path = new System.Drawing.Drawing2D.GraphicsPath();
            float d = radius * 2f;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        // (Letters set apart, as on the site.)
        static void Spaced(Graphics g, string text, Font font, Brush brush, float x, float y, float gap)
        {
            foreach (char c in text)
            {
                string one = c.ToString();
                g.DrawString(one, font, brush, x, y, StringFormat.GenericTypographic);
                x += g.MeasureString(one, font, 1000, StringFormat.GenericTypographic).Width + gap + (c == ' ' ? font.Size * 0.3f : 0f);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            double t = (DateTime.UtcNow - began).TotalSeconds;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

            // The film of the planet turning ; until it is there (or without it), its still picture, drifting very slowly.
            Bitmap moving = null;
            if (film != null && !noFilm)
            {
                try { moving = FilmFrame(); }
                catch (Exception wrong) { noFilm = true; filmError = wrong.ToString(); }
            }
            if (moving != null && filmSince == DateTime.MinValue) filmSince = DateTime.UtcNow;
            double shown = moving == null ? 0.0 : Math.Min(1.0, (DateTime.UtcNow - filmSince).TotalSeconds / 0.4);
            // (The still picture is the first picture of the film, drawn just as the film is: the film then starts from it
            // without anything to be seen. It used to drift and come nearer while it waited, and the film came in over it
            // through a second of two pictures that did not match: "a horrible fade right at the start"; user, 2026-12-01.)
            if (background != null && shown < 1.0) g.DrawImage(background, 0, 0, W, H);
            if (moving != null)
            {
                // (It comes in over the still picture in a little more than a second.)
                if (shown >= 1.0) g.DrawImageUnscaled(moving, 0, 0);
                else
                {
                    System.Drawing.Imaging.ColorMatrix fade = new System.Drawing.Imaging.ColorMatrix();
                    fade.Matrix33 = (float) shown;
                    using (System.Drawing.Imaging.ImageAttributes how = new System.Drawing.Imaging.ImageAttributes())
                    {
                        how.SetColorMatrix(fade);
                        g.DrawImage(moving, new Rectangle(0, 0, W, H), 0, 0, W, H, GraphicsUnit.Pixel, how);
                    }
                }
            }
            // Stars that twinkle over the sky of the still picture.
            for (int n = 0; n < stars.Length && noFilm; n += 3)   // (only where no film can be played: they would go out as it starts)
            {
                double glow = 0.5 + 0.5 * Math.Sin(t * (0.6 + stars[n + 2] * 0.25) + stars[n + 2]);
                int alpha = (int) (30 + 150 * glow * glow);
                float size = 1.2f + 1.3f * (float) glow;
                using (SolidBrush star = new SolidBrush(Color.FromArgb(alpha, 255, 244, 224)))
                    g.FillEllipse(star, stars[n] * W, stars[n + 1] * H * 0.5f, size, size);
            }
            // Darker toward the bottom and the left, where the words are.
            using (System.Drawing.Drawing2D.LinearGradientBrush shade = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, W, H + 1), Color.FromArgb(0, Ink), Color.FromArgb(225, Ink), 90f))
                g.FillRectangle(shade, 0, 0, W, H);
            using (System.Drawing.Drawing2D.LinearGradientBrush side = new System.Drawing.Drawing2D.LinearGradientBrush(new Rectangle(0, 0, W / 2 + 1, H), Color.FromArgb(90, Ink), Color.FromArgb(0, Ink), 0f))
                g.FillRectangle(side, 0, 0, W / 2, H);

            // The name.
            if (logo != null) g.DrawImage(logo, 40, 40, 56, 56);
            using (Font small = new Font("Segoe UI Semibold", 8.5f))
            using (SolidBrush gold = new SolidBrush(Gold))
                Spaced(g, "PVP FACTION", small, gold, 112, 44, 2.6f);
            using (Font big = new Font("Segoe UI", 40f, FontStyle.Bold))
            using (SolidBrush white = new SolidBrush(Color.FromArgb(244, 246, 250)))
                Spaced(g, "KHÔRA", big, white, 108, 54, 5f);
            using (Font plain = new Font(Tr.Family(Tr.Lang, false), 9.5f))
            using (SolidBrush grey = new SolidBrush(Color.FromArgb(170, 178, 192)))
                if (pack.Length > 0) g.DrawString(Tr.T("version", pack), plain, grey, 112, 122);

            // What is going on, and how far along (Arabic from the right of its place).
            using (Font plain = new Font(Tr.Family(Tr.Lang, false), 10.5f))
            using (SolidBrush ink = new SolidBrush(failed ? Color.FromArgb(255, 132, 118) : Color.FromArgb(226, 230, 238)))
            using (StringFormat way = new StringFormat(Tr.Rtl ? StringFormatFlags.DirectionRightToLeft : 0))
                {
                    // (Deux lignes tiennent dans 44 points ; un message plus long monte d'autant, il n'est pas coupé.)
                    string message = Tr.Show(status);
                    float tall = Math.Max(44f, g.MeasureString(message, plain, new SizeF(W - 300, 400), way).Height + 2f);
                    g.DrawString(message, plain, ink, new RectangleF(40, H - 60 - tall, W - 300, tall), way);
                }
            if (McShown)
            using (Font note = new Font(Tr.Family(Tr.Lang, false), 8.5f))
            using (SolidBrush dim = new SolidBrush(Color.FromArgb(overMc ? 235 : 140, 226, 230, 238)))
            using (StringFormat side = new StringFormat(Tr.Rtl ? StringFormatFlags.DirectionRightToLeft : 0))
                g.DrawString(Tr.Show(Tr.Key(classic ? "mc_classic" : "mc_store")), note, dim, McBox, side);
            RectangleF track = new RectangleF(40, H - 52, W - 300, 6);
            using (System.Drawing.Drawing2D.GraphicsPath path = Rounded(track, 3f))
            using (SolidBrush dim = new SolidBrush(Color.FromArgb(60, 255, 255, 255)))
                g.FillPath(dim, path);
            float filled = (float) Math.Max(0.0, Math.Min(1.0, progress)) * track.Width;
            if (filled > 6f)
            {
                RectangleF done = new RectangleF(track.X, track.Y, filled, track.Height);
                using (System.Drawing.Drawing2D.GraphicsPath path = Rounded(done, 3f))
                using (System.Drawing.Drawing2D.LinearGradientBrush fill = new System.Drawing.Drawing2D.LinearGradientBrush(new RectangleF(track.X, track.Y, track.Width + 1, track.Height), Ember, Gold, 0f))
                    g.FillPath(fill, path);
                // (A light that runs along it while it works.)
                if (!ready && !failed)
                {
                    float at = track.X + (float) ((t * 0.9) % 1.0) * filled;
                    using (SolidBrush light = new SolidBrush(Color.FromArgb(150, 255, 255, 255)))
                        g.FillEllipse(light, Math.Min(at, track.X + filled - 10f), track.Y - 1f, 10f, 8f);
                }
            }

            // Play.
            RectangleF button = PlayBox;
            if (overPlay && !downPlay) button.Inflate(2f, 2f);
            using (System.Drawing.Drawing2D.GraphicsPath path = Rounded(button, 10f))
            {
                if (ready)
                {
                    // (It breathes a little while it waits to be clicked.)
                    int halo = (int) (40 + 30 * Math.Sin(t * 2.2));
                    RectangleF around = button;
                    around.Inflate(5f, 5f);
                    using (System.Drawing.Drawing2D.GraphicsPath wide = Rounded(around, 14f))
                    using (SolidBrush haze = new SolidBrush(Color.FromArgb(overPlay ? 90 : halo, Gold)))
                        g.FillPath(haze, wide);
                    using (System.Drawing.Drawing2D.LinearGradientBrush fill = new System.Drawing.Drawing2D.LinearGradientBrush(button, downPlay ? Ember : Gold, downPlay ? Color.FromArgb(214, 122, 10) : Ember, 90f))
                        g.FillPath(fill, path);
                }
                else
                {
                    using (SolidBrush dim = new SolidBrush(Color.FromArgb(70, 255, 255, 255)))
                        g.FillPath(dim, path);
                }
            }
            using (Font bold = new Font(Tr.Family(Tr.Lang, false), Tr.Complex(Tr.Lang) ? 14f : 13.5f, FontStyle.Bold))
            using (SolidBrush ink = new SolidBrush(ready ? Color.FromArgb(34, 22, 4) : Color.FromArgb(150, 255, 255, 255)))
            {
                string word = Tr.T("play");
                if (Tr.Complex(Tr.Lang))
                {
                    // (Joined letters, or letters that stand apart by themselves: drawn whole.)
                    using (StringFormat centre = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                        g.DrawString(word, bold, ink, button, centre);
                }
                else
                {
                    float wide = 0f;
                    foreach (char c in word) wide += g.MeasureString(c.ToString(), bold, 1000, StringFormat.GenericTypographic).Width + 3f;
                    Spaced(g, word, bold, ink, button.X + (button.Width - wide + 3f) / 2f, button.Y + (button.Height - bold.GetHeight(g)) / 2f, 3f);
                }
            }

#if STORE
            PaintBox(g);
#endif
            // Close.
            if (overClose)
                using (SolidBrush red = new SolidBrush(Color.FromArgb(200, 214, 64, 54)))
                using (System.Drawing.Drawing2D.GraphicsPath path = Rounded(CloseBox, 6f))
                    g.FillPath(red, path);
            using (Pen cross = new Pen(Color.FromArgb(overClose ? 255 : 190, 255, 255, 255), 1.6f))
            {
                g.DrawLine(cross, CloseBox.X + 12, CloseBox.Y + 10, CloseBox.Right - 12, CloseBox.Bottom - 10);
                g.DrawLine(cross, CloseBox.Right - 12, CloseBox.Y + 10, CloseBox.X + 12, CloseBox.Bottom - 10);
            }
            // The language: its short name and a little arrow ; a click opens the choice.
            using (System.Drawing.Drawing2D.GraphicsPath path = Rounded(LangBox, 13f))
            using (SolidBrush back = new SolidBrush(Color.FromArgb(overLang ? 120 : 80, 0, 0, 0)))
            using (Pen rim = new Pen(Color.FromArgb(70, 255, 255, 255)))
            {
                g.FillPath(back, path);
                g.DrawPath(rim, path);
            }
            using (Font tiny = new Font(Tr.Family(Tr.Lang, true), 8.5f))
            using (Pen arrow = new Pen(Color.FromArgb(overLang ? 255 : 200, Gold), 1.6f))
            using (SolidBrush ink = new SolidBrush(Color.FromArgb(overLang ? 255 : 220, 255, 255, 255)))
            using (StringFormat middle = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                // (A little globe of two lines, the name, and the arrow that says it opens.)
                float gx = LangBox.X + 15, gy = LangBox.Y + LangBox.Height / 2f;
                g.DrawEllipse(arrow, gx - 6, gy - 6, 12, 12);
                g.DrawEllipse(arrow, gx - 2.6f, gy - 6, 5.2f, 12);
                g.DrawLine(arrow, gx - 6, gy, gx + 6, gy);
                g.DrawString(Tr.Short[Tr.Lang], tiny, ink, new RectangleF(LangBox.X + 22, LangBox.Y, LangBox.Width - 40, LangBox.Height), middle);
                float ax = LangBox.Right - 15;
                g.DrawLine(arrow, ax - 4, gy - 2, ax, gy + 2);
                g.DrawLine(arrow, ax, gy + 2, ax + 4, gy - 2);
            }

            // The first time: the question, over everything, until it is answered.
            if (asking)
            {
                using (SolidBrush veil = new SolidBrush(Color.FromArgb(190, Ink)))
                    g.FillRectangle(veil, 0, 0, W, H);
                RectangleF panel = Panel;
                using (System.Drawing.Drawing2D.GraphicsPath path = Rounded(panel, 14f))
                using (SolidBrush back = new SolidBrush(Color.FromArgb(245, 16, 19, 27)))
                using (Pen rim = new Pen(Color.FromArgb(120, Gold)))
                {
                    g.FillPath(back, path);
                    g.DrawPath(rim, path);
                }
                // The question, in the language under the mouse (or, while it is on none, in each language in turn: the
                // player who reads none of the others finds his own).
                int said = overAsk >= 0 ? overAsk : closable ? Tr.Lang : (int) (t / 1.6) % Tr.Codes.Length;
                using (Font big = new Font(Tr.Family(said, true), 13f))
                using (SolidBrush white = new SolidBrush(Color.FromArgb(244, 246, 250)))
                using (StringFormat middle = new StringFormat { Alignment = StringAlignment.Center })
                {
                    int keep = Tr.Lang;
                    Tr.Lang = said;
                    g.DrawString(Tr.T("choose"), big, white, new RectangleF(panel.X, panel.Y + 22, panel.Width, 30), middle);
                    Tr.Lang = keep;
                }
                using (StringFormat centre = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    for (int n = 0; n < Tr.Codes.Length; n++)
                    {
                        RectangleF b = Ask(n);
                        bool over = n == overAsk, chosen = closable && n == Tr.Lang;
                        if (over) b.Inflate(2f, 2f);
                        using (System.Drawing.Drawing2D.GraphicsPath path = Rounded(b, 10f))
                        using (System.Drawing.Drawing2D.LinearGradientBrush fill = new System.Drawing.Drawing2D.LinearGradientBrush(b, Gold, Ember, 90f))
                        using (SolidBrush dim = new SolidBrush(Color.FromArgb(chosen ? 70 : 40, 255, 255, 255)))
                        using (Pen rim = new Pen(Color.FromArgb(200, Gold), 1.4f))
                        {
                            g.FillPath(over ? (Brush) fill : dim, path);
                            if (chosen && !over) g.DrawPath(rim, path);
                        }
                        using (Font bold = new Font(Tr.Family(n, false), Tr.Complex(n) ? 12f : 11.5f, FontStyle.Bold))
                        using (SolidBrush ink = new SolidBrush(over ? Color.FromArgb(34, 22, 4) : Color.FromArgb(240, 255, 255, 255)))
                            g.DrawString(Tr.Names[n], bold, ink, b, centre);
                    }
                }
            }

            using (Pen edge = new Pen(Color.FromArgb(46, 255, 255, 255)))
                g.DrawRectangle(edge, 0, 0, W - 1, H - 1);
        }

        void Ui(Action action)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(action); }
            catch (Exception) { }
        }

#if ESSAI
        public void StatusForTest(string text) { status = text; failed = true; }
        public void ClickForTest(string at)
        {
            classic = Updater.Classic;
            if (at == "0") return;
            string[] xy = at.Split(',');
            OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, int.Parse(xy[0]), int.Parse(xy[1]), 0));
            OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, int.Parse(xy[0]), int.Parse(xy[1]), 0));
        }
#endif

        void Work()
        {
            Updater updater = new Updater();
            updater.Status = delegate(string s) { Program.Log(Tr.Fr(s)); Ui(delegate { status = s; }); };
            updater.Film = delegate(string print)
            {
                Thread fetch = new Thread(delegate() { FetchFilm(print); });
                fetch.IsBackground = true;
                fetch.Start();
            };
            updater.Progress = delegate(double p) { Ui(delegate { progress = p; }); };
            try
            {
                updater.Run();
                Ui(delegate
                {
                    pack = updater.Pack;
                    progress = 1.0;
                    ready = true;
                });
            }
            catch (RestartException)
            {
                Ui(delegate { Close(); });
            }
            catch (Exception e)
            {
                Program.Log("ECHEC : " + Tr.Fr(e.ToString()));
                string message = e.Message;
                Ui(delegate
                {
#if STORE
                    if (!Directory.Exists(Program.McDir))
                    {
                        box = Updater.StoreLauncherInstalled() || Updater.ClassicInstalled() ? 2 : 1;
                        message = "";
                    }
#endif
                    failed = true;
                    status = message;
                });
            }
        }

        void Play()
        {
            ready = false;
            status = Tr.Key("opening");
            Thread opener = new Thread(delegate()
            {
                bool opened = Updater.OpenOfficialLauncher();
                Ui(delegate
                {
                    if (opened)
                    {
                        if (Updater.Note != null) MessageBox.Show(this, Tr.Show(Updater.Note), "Khôra", MessageBoxButtons.OK, MessageBoxIcon.Information,
                            MessageBoxDefaultButton.Button1, Tr.Rtl ? MessageBoxOptions.RightAlign | MessageBoxOptions.RtlReading : 0);
                        Close();
                    }
                    else
                    {
                        status = Tr.Key("not_found");
                        ready = true;
                    }
                });
            });
            opener.IsBackground = true;
            opener.Start();
        }
    }
}
