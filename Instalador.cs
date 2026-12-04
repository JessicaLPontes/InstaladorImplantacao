// Instalador Gourmet - instalador com interface grafica (sem janela de cmd).
// Compila com o csc.exe que ja vem no .NET Framework do Windows. Veja compilar.bat.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;

namespace InstaladorGourmet
{
    static class Program
    {
        
        static readonly string URL_STATUS = D("5ff133b572be75020dbc78932eb5760d3277a206d466a9d2e159fa438d42d19aba4aed8052d7136e7ef13fb207884736488542f73d5d89b2c26c9623b66ebbbad931ff71");

        static readonly string URL_API = D("5ff133b572be75020ca96ec93caf2c0f2266a41cd275a6d4f54cf1498b0dd690a40cc08b0fd3157f74d81dae4798473348");

        
        static readonly string SEGREDO = D("44ed179d77cf09400cef47f63ea865343760be4ddc4eacf9c564a9469b0b8a90a537c5b16de11d79");

        internal const int TIMEOUT_MS = 8000;

        internal const string MSG_BLOQUEIO = "Este instalador foi desativado. Entre em contato com o desenvolvedor.";
        internal const string MSG_SEM_INTERNET = "Sem internet. Conecte-se e tente novamente.";

        // Senha pedida antes de abrir o instalador. Troque antes de distribuir;
        // isso so afasta curiosos, nao substitui um controle de acesso de verdade.
        internal const string SENHA_SUPORTE = "suporte";
        internal const int MAX_TENTATIVAS_SENHA = 3;

        // Pastas usadas pela instalacao. Nao sao fixas em C: - veja LocalizarPastas().
        internal static string BASE_DIR;
        internal static string INST_DIR;
        internal static string BDE_DIR;
        internal static string FB_DIR;
        internal static string UNIDADE_SISTEMA; // ex.: "C:\" - onde o Windows esta instalado

        // ------------------------------------------------------------

        
        static string D(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return "";
            byte[] k = { 0x3A, 0x91, 0x5C, 0xE7, 0x28, 0xB4, 0x6D, 0x13 };
            byte[] b = new byte[hex.Length / 2];
            for (int i = 0; i < b.Length; i++)
                b[i] = (byte)(Convert.ToByte(hex.Substring(i * 2, 2), 16) ^ k[i % 8] ^ (byte)(i * 7 + 13));
            return Encoding.UTF8.GetString(b);
        }

        // Acha a pasta GOURMET (procurando em varios discos) e monta os
        // demais caminhos a partir de pastas reais do Windows.
        static bool LocalizarPastas()
        {
            UNIDADE_SISTEMA = Environment.GetEnvironmentVariable("SystemDrive") ?? "C:";
            if (!UNIDADE_SISTEMA.EndsWith(@"\")) UNIDADE_SISTEMA += @"\";

            string encontrada = null;
            string[] letras = { "C", "D", "E", "F", "G", "H" };
            foreach (string letra in letras)
            {
                string candidato = letra + @":\GOURMET";
                if (Directory.Exists(candidato)) { encontrada = candidato; break; }
            }

            if (encontrada == null)
            {
                using (var fbd = new FolderBrowserDialog())
                {
                    fbd.Description = "Nao encontrei a pasta GOURMET automaticamente. Selecione-a (por exemplo, D:\\GOURMET).";
                    if (fbd.ShowDialog() != DialogResult.OK)
                    {
                        MessageBox.Show(
                            "E necessario informar a pasta GOURMET para continuar.",
                            "Instalador Implantacao", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return false;
                    }
                    encontrada = fbd.SelectedPath;
                }
            }

            BASE_DIR = encontrada;
            INST_DIR = Path.Combine(BASE_DIR, "01 Instaladores (basico)");
            BDE_DIR = Path.Combine(ProgramFilesX86(), @"Borland\Common Files\BDE");
            FB_DIR = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Firebird\Firebird_2_5");
            return true;
        }

        // Em Windows 32 bits nao existe "Program Files (x86)"; cai para o normal.
        static string ProgramFilesX86()
        {
            string p = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            return string.IsNullOrEmpty(p) ? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles) : p;
        }

        [STAThread]
        static int Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            string mensagem;
            string estado = ConsultarStatus(out mensagem);

            // Sem internet = nao instala.
            if (estado == "OFFLINE")
            {
                MessageBox.Show(MSG_SEM_INTERNET, "Instalador Implantacao",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 2;
            }

            if (estado != "ATIVO")
            {
                MessageBox.Show(
                    string.IsNullOrEmpty(mensagem) ? MSG_BLOQUEIO : mensagem,
                    "Instalador Implantacao", MessageBoxButtons.OK, MessageBoxIcon.Stop);
                return 1;
            }

            if (!ValidarSenha())
                return 3;

            if (!LocalizarPastas())
                return 4;

            Application.Run(new MainForm());
            return 0;
        }

        // Pede a senha de suporte antes de liberar a janela de instalacao.
        static bool ValidarSenha()
        {
            for (int tentativa = 1; tentativa <= MAX_TENTATIVAS_SENHA; tentativa++)
            {
                using (var dlg = new SenhaForm())
                {
                    if (dlg.ShowDialog() != DialogResult.OK)
                        return false; // usuario cancelou

                    if (dlg.SenhaDigitada == SENHA_SUPORTE)
                        return true;

                    MessageBox.Show(
                        "Senha incorreta (tentativa " + tentativa + " de " + MAX_TENTATIVAS_SENHA + ").",
                        "Instalador Implantacao", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            MessageBox.Show(
                "Numero de tentativas excedido.",
                "Instalador Implantacao", MessageBoxButtons.OK, MessageBoxIcon.Stop);
            return false;
        }

        // 
        //
        internal static string ConsultarStatus(out string mensagem)
        {
            mensagem = null;
            return URL_API.Length > 0 ? ConsultarApi(out mensagem) : ConsultarTxt(out mensagem);
        }

        // 
        // 
        
        static string ConsultarApi(out string mensagem)
        {
            mensagem = null;
            string nonce = Guid.NewGuid().ToString("N");
            string sep = URL_API.Contains("?") ? "&" : "?";
            string texto = Baixar(URL_API + sep + "n=" + nonce);
            if (texto == null) return "OFFLINE";

            texto = texto.Trim();
            string st = ExtrairJson(texto, "status");
            string n = ExtrairJson(texto, "n");
            string sig = ExtrairJson(texto, "sig");
            if (st == null || n != nonce || sig == null) return "BLOQUEADO";
            if (!string.Equals(sig, Assinar(st + "|" + n), StringComparison.OrdinalIgnoreCase))
                return "BLOQUEADO";

            mensagem = ExtrairJson(texto, "mensagem");
            return st.Trim().ToUpperInvariant() == "ATIVO" ? "ATIVO" : "BLOQUEADO";
        }

        // 
        //   
        static string ConsultarTxt(out string mensagem)
        {
            mensagem = null;
            string texto = Baixar(URL_STATUS);
            if (texto == null) return "OFFLINE";

            texto = texto.Trim();
            if (texto.Length == 0) return "BLOQUEADO";

            if (texto.StartsWith("{"))
            {
                string st = ExtrairJson(texto, "status");
                mensagem = ExtrairJson(texto, "mensagem");
                return (st != null && st.Trim().ToUpperInvariant() == "ATIVO") ? "ATIVO" : "BLOQUEADO";
            }

            string[] linhas = texto.Replace("\r", "").Split('\n');
            if (linhas.Length > 1) mensagem = linhas[1].Trim();
            return linhas[0].Trim().ToUpperInvariant() == "ATIVO" ? "ATIVO" : "BLOQUEADO";
        }

        // GET simples; devolve null em qualquer falha (rede, timeout, HTTP de erro).
        static string Baixar(string url)
        {
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; // TLS 1.2
                string sep = url.Contains("?") ? "&" : "?";
                var req = (HttpWebRequest)WebRequest.Create(url + sep + "t=" + DateTime.UtcNow.Ticks);
                req.Timeout = TIMEOUT_MS;
                req.ReadWriteTimeout = TIMEOUT_MS;
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
                req.Headers[HttpRequestHeader.CacheControl] = "no-cache";
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    return sr.ReadToEnd();
                }
            }
            catch
            {
                return null;
            }
        }

        static string Assinar(string msg)
        {
            using (var h = new HMACSHA256(Encoding.UTF8.GetBytes(SEGREDO)))
            {
                byte[] r = h.ComputeHash(Encoding.UTF8.GetBytes(msg));
                var sb = new StringBuilder();
                foreach (byte x in r) sb.Append(x.ToString("x2"));
                return sb.ToString();
            }
        }

        // Leitor minimo de "chave":"valor" (strings simples, sem aninhamento).
        static string ExtrairJson(string json, string chave)
        {
            string alvo = "\"" + chave + "\"";
            int i = json.IndexOf(alvo, StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            i = json.IndexOf(':', i + alvo.Length);
            if (i < 0) return null;
            i = json.IndexOf('"', i + 1);
            if (i < 0) return null;
            int f = json.IndexOf('"', i + 1);
            if (f < 0) return null;
            return json.Substring(i + 1, f - i - 1);
        }
    }

    // 
    // Tema escuro compartilhado pelas janelas.
    // 
    static class Tema
    {
        public static readonly Color Fundo = Color.FromArgb(30, 30, 34);
        public static readonly Color Campo = Color.FromArgb(20, 20, 23);
        public static readonly Color Texto = Color.FromArgb(232, 232, 238);
        public static readonly Color TextoSuave = Color.FromArgb(150, 150, 164);
        public static readonly Color Azul = Color.FromArgb(37, 124, 255);
        public static readonly Color AzulHover = Color.FromArgb(82, 152, 255);
        public static readonly Color Roxo = Color.FromArgb(139, 92, 246);
        public static readonly Color RoxoHover = Color.FromArgb(167, 128, 250);
        public static readonly Color Cinza = Color.FromArgb(62, 62, 70);
        public static readonly Color CinzaHover = Color.FromArgb(84, 84, 94);
        public static readonly Color AvisoFundo = Color.FromArgb(56, 46, 16);
        public static readonly Color AvisoTexto = Color.FromArgb(255, 205, 80);

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int valor, int tamanho);

        // Barra de titulo escura (Windows 10/11). Em versoes antigas nao faz nada.
        public static void BarraEscura(Form f)
        {
            try
            {
                int v = 1;
                if (DwmSetWindowAttribute(f.Handle, 20, ref v, 4) != 0)
                    DwmSetWindowAttribute(f.Handle, 19, ref v, 4);
            }
            catch { }
        }

        public static void Janela(Form f)
        {
            f.BackColor = Fundo;
            f.ForeColor = Texto;
            f.HandleCreated += (s, e) => BarraEscura(f);
            try { f.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        }

        public static void Botao(Button b, Color cor, Color hover)
        {
            b.UseVisualStyleBackColor = false;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = hover;
            b.FlatAppearance.MouseDownBackColor = cor;
            b.BackColor = cor;
            b.ForeColor = Color.White;
            b.Font = new Font("Segoe UI", 9.5F, FontStyle.Bold);
            b.Cursor = Cursors.Hand;
        }

        public static void Desabilitar(Button b)
        {
            b.Enabled = false;
            b.BackColor = Cinza;
            b.ForeColor = TextoSuave;
            b.Cursor = Cursors.Default;
        }
    }

    // 
    // Janela pequena que pede a senha de suporte.
    // 
    public class SenhaForm : Form
    {
        public string SenhaDigitada { get; private set; }
        readonly TextBox txtSenha;

        public SenhaForm()
        {
            Text = "Instalador Implantacao";
            ClientSize = new Size(360, 140);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            MinimizeBox = false;
            Font = new Font("Segoe UI", 9F);
            Tema.Janela(this);

            var lbl = new Label
            {
                Text = "Informe a senha de suporte para continuar:",
                AutoSize = true,
                ForeColor = Tema.Texto,
                Location = new Point(20, 20)
            };

            txtSenha = new TextBox
            {
                UseSystemPasswordChar = true,
                Location = new Point(20, 48),
                Width = 320,
                BackColor = Tema.Campo,
                ForeColor = Tema.Texto,
                BorderStyle = BorderStyle.FixedSingle
            };

            var btnOk = new Button
            {
                Text = "OK",
                Location = new Point(185, 85),
                Size = new Size(75, 30),
                DialogResult = DialogResult.OK
            };
            Tema.Botao(btnOk, Tema.Azul, Tema.AzulHover);

            var btnCancelar = new Button
            {
                Text = "Cancelar",
                Location = new Point(265, 85),
                Size = new Size(75, 30),
                DialogResult = DialogResult.Cancel
            };
            Tema.Botao(btnCancelar, Tema.Cinza, Tema.CinzaHover);

            AcceptButton = btnOk;
            CancelButton = btnCancelar;

            btnOk.Click += (s, e) => { SenhaDigitada = txtSenha.Text; };

            Controls.Add(lbl);
            Controls.Add(txtSenha);
            Controls.Add(btnOk);
            Controls.Add(btnCancelar);

            Shown += (s, e) => txtSenha.Focus();
        }
    }

    // 
    // Janela principal: lembrete, log, barra de progresso e botoes.
    // 
    public class MainForm : Form
    {
        TextBox log;
        ProgressBar progress;
        Button btnEstacao;
        Button btnServidor;
        BackgroundWorker worker;
        string modoAtual;

        public MainForm()
        {
            Text = "Instalador Implantacao";
            ClientSize = new Size(600, 450);
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = true;
            Font = new Font("Segoe UI", 9F);
            Tema.Janela(this);

            var titulo = new Label
            {
                Text = "Instalador Implantacao",
                Font = new Font("Segoe UI", 14F, FontStyle.Bold),
                ForeColor = Tema.Texto,
                AutoSize = true,
                Location = new Point(20, 15)
            };

            var lblStatus = new Label
            {
                Text = "Escolha o tipo de instalacao.",
                AutoSize = true,
                ForeColor = Tema.TextoSuave,
                Location = new Point(22, 48)
            };

            var aviso = new Label
            {
                Text = "\u26A0  Lembrete: a pasta GOURMET precisa estar no disco local deste computador (ex.: C:\\GOURMET) antes de iniciar a instalacao.",
                Location = new Point(20, 74),
                Size = new Size(560, 40),
                Padding = new Padding(10, 0, 10, 0),
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Tema.AvisoFundo,
                ForeColor = Tema.AvisoTexto
            };

            log = new TextBox
            {
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Location = new Point(20, 124),
                Size = new Size(560, 184),
                BackColor = Tema.Campo,
                ForeColor = Tema.Texto,
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 9F)
            };

            progress = new ProgressBar
            {
                Location = new Point(20, 316),
                Size = new Size(560, 18),
                Style = ProgressBarStyle.Marquee,
                MarqueeAnimationSpeed = 0
            };

            btnEstacao = new Button
            {
                Text = "Instalacao Estacao",
                Location = new Point(270, 344),
                Size = new Size(150, 38)
            };
            Tema.Botao(btnEstacao, Tema.Azul, Tema.AzulHover);
            btnEstacao.Click += (s, e) => IniciarInstalacao("ESTACAO");

            btnServidor = new Button
            {
                Text = "Instalacao Servidor",
                Location = new Point(430, 344),
                Size = new Size(150, 38)
            };
            Tema.Botao(btnServidor, Tema.Roxo, Tema.RoxoHover);
            btnServidor.Click += (s, e) => IniciarInstalacao("SERVIDOR");

            var rodape = new Label
            {
                Text = "Desenvolvido por Jessica Pontes",
                AutoSize = true,
                Font = new Font("Segoe UI", 8F, FontStyle.Italic),
                ForeColor = Tema.TextoSuave,
                Location = new Point(20, 420)
            };

            Controls.Add(titulo);
            Controls.Add(lblStatus);
            Controls.Add(aviso);
            Controls.Add(log);
            Controls.Add(progress);
            Controls.Add(btnEstacao);
            Controls.Add(btnServidor);
            Controls.Add(rodape);

            worker = new BackgroundWorker();
            worker.WorkerReportsProgress = true;
            worker.DoWork += Worker_DoWork;
            worker.ProgressChanged += (s, e) => Logar(Convert.ToString(e.UserState));
            worker.RunWorkerCompleted += Worker_RunWorkerCompleted;

            // Lembrete logo ao abrir, antes de qualquer clique de instalacao.
            Shown += (s, e) => MessageBox.Show(
                "Antes de iniciar: a pasta GOURMET precisa estar no disco local do computador " +
                "(por exemplo, C:\\GOURMET), e nao em pendrive, rede ou pasta compartilhada.",
                "Lembrete", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // Confere se a pasta GOURMET esta num disco fixo do computador.
        static bool DiscoLocal()
        {
            try
            {
                string raiz = Path.GetPathRoot(Program.BASE_DIR);
                if (string.IsNullOrEmpty(raiz) || raiz.StartsWith(@"\\")) return false;
                return new DriveInfo(raiz).DriveType == DriveType.Fixed;
            }
            catch { return true; } // nao deu para checar: nao atrapalha
        }

        void IniciarInstalacao(string modo)
        {
            if (!DiscoLocal())
            {
                var r = MessageBox.Show(
                    "A pasta GOURMET (" + Program.BASE_DIR + ") nao parece estar em um disco local." +
                    Environment.NewLine + Environment.NewLine + "Deseja continuar mesmo assim?",
                    "Instalador Implantacao", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (r != DialogResult.Yes) return;
            }

            modoAtual = modo;
            Tema.Desabilitar(btnEstacao);
            Tema.Desabilitar(btnServidor);
            progress.MarqueeAnimationSpeed = 30;
            log.Clear();
            worker.RunWorkerAsync(modo);
        }

        void Logar(string linha)
        {
            log.AppendText(linha + Environment.NewLine);
        }

        void Worker_DoWork(object sender, DoWorkEventArgs e)
        {
            var bw = (BackgroundWorker)sender;
            string modo = (string)e.Argument;
            try
            {
                Instalador.Executar(bw, modo);
                e.Result = true;
            }
            catch (Exception ex)
            {
                bw.ReportProgress(0, "ERRO: " + ex.Message);
                e.Result = false;
            }
        }

        void Worker_RunWorkerCompleted(object sender, RunWorkerCompletedEventArgs e)
        {
            progress.MarqueeAnimationSpeed = 0;
            bool ok = (e.Result is bool) && (bool)e.Result;
            Logar(ok ? "Instalacao concluida." : "Instalacao interrompida por erro.");
            btnEstacao.Text = "Concluido";
            btnServidor.Text = "Concluido";

            if (ok && modoAtual == "ESTACAO")
            {
                Logar("LEMBRETE: edite o CONFIGPRG sempre!");
                MessageBox.Show(
                    "Instalacao concluida com sucesso." + Environment.NewLine + Environment.NewLine +
                    "Lembre de editar o CONFIGPRG sempre!",
                    "Instalador Implantacao", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                MessageBox.Show(
                    ok ? "Instalacao concluida com sucesso." : "A instalacao encontrou um erro. Veja o log na janela.",
                    "Instalador Implantacao",
                    MessageBoxButtons.OK,
                    ok ? MessageBoxIcon.Information : MessageBoxIcon.Error);
            }
        }
    }

    //
    // Passos da instalacao
    // 

    static class Instalador
    {
        public static void Executar(BackgroundWorker bw, string modo)
        {
            VerificarAdmin();

            bw.ReportProgress(0, "Abrindo instalador do BDE 7...");
            ExecutarEAguardar(Path.Combine(Program.INST_DIR, @"BDE_7\bde.exe"), bw);

            bw.ReportProgress(0, "Criando atalho do BDEADMIN...");
            CriarAtalho("BDEADMIN", Path.Combine(Program.BDE_DIR, "BDEADMIN.exe"));

            bw.ReportProgress(0, "Copiando IDAPI32.CFG...");
            CopiarArquivo(Path.Combine(Program.INST_DIR, "IDAPI32.CFG"), Path.Combine(Program.BDE_DIR, "IDAPI32.CFG"), bw);

            bw.ReportProgress(0, "Abrindo instalador do Firebird 2.5...");
            ExecutarEAguardar(Path.Combine(Program.INST_DIR, @"FIREBIRD 2.5\Firebird-2.5.2.26540_0_x64.exe"), bw);

            bw.ReportProgress(0, "Copiando arquivos do Firebird...");
            CopiarArquivo(Path.Combine(Program.FB_DIR, @"bin\fbclient.dll"), Path.Combine(Program.UNIDADE_SISTEMA, "fbclient.dll"), bw);
            CopiarArquivo(Path.Combine(Program.FB_DIR, @"bin\gbak.exe"), Path.Combine(Program.UNIDADE_SISTEMA, "gbak.exe"), bw);
            CopiarArquivo(Path.Combine(Program.FB_DIR, @"bin\gfix.exe"), Path.Combine(Program.UNIDADE_SISTEMA, "gfix.exe"), bw);
            CopiarArquivo(Path.Combine(Program.BASE_DIR, "security2.fdb"), Path.Combine(Program.FB_DIR, "security2.fdb"), bw);
            CopiarArquivo(Path.Combine(Program.BASE_DIR, "CONFIGPRG.txt"), Path.Combine(Program.UNIDADE_SISTEMA, "CONFIGPRG.txt"), bw);

            bw.ReportProgress(0, "Criando atalho do IBOConsole...");
            CriarAtalho("IBOConsole", Path.Combine(Program.INST_DIR, @"IBOConsole\IBOConsole.exe"));

            bw.ReportProgress(0, "Copiando arquivos CAPICOM...");
            string winDir = Environment.GetEnvironmentVariable("windir");
            if (string.IsNullOrEmpty(winDir)) winDir = Path.Combine(Program.UNIDADE_SISTEMA, "Windows");
            string systemLegado = Path.Combine(winDir, "System");
            string system32 = Environment.GetFolderPath(Environment.SpecialFolder.System);
            string sysWow64 = Environment.GetFolderPath(Environment.SpecialFolder.SystemX86);

            string capicomSrc = Path.Combine(Program.INST_DIR, "CAPICOM");
            CopiarPasta(capicomSrc, systemLegado, bw);
            CopiarPasta(capicomSrc, system32, bw);
            CopiarPasta(capicomSrc, sysWow64, bw);

            string instalaBat = Path.Combine(systemLegado, "instala.bat");
            if (File.Exists(instalaBat))
            {
                bw.ReportProgress(0, "Executando instala.bat do CAPICOM...");
                bool terminou = ExecutarOculto("cmd.exe", "/c \"" + instalaBat + "\"", systemLegado, 15000);
                if (!terminou)
                    bw.ReportProgress(0, "AVISO: instala.bat nao terminou em 15s (provavelmente esperava uma tecla). Encerrado e seguindo em frente.");
            }

            RegistrarDll(Path.Combine(sysWow64, "capicom.dll"));
            RegistrarDll(Path.Combine(system32, "capicom.dll"));

            bw.ReportProgress(0, "Criando atalhos do Gourmet...");
            CriarAtalho("MOVIMENTO_NFCE", Path.Combine(Program.BASE_DIR, @"BIN\MOVIMENTO_NFCE.exe"));
            CriarAtalho("Gourmet", Path.Combine(Program.BASE_DIR, @"BIN\Gourmet.exe"));
            CriarAtalho("SUPORTE 3LM Client", Path.Combine(Program.INST_DIR, "SUPORTE 3LM Client.exe"));

            if (modo == "SERVIDOR")
            {
                bw.ReportProgress(0, "Criando atalho do GI (instalacao servidor)...");
                CriarAtalho("GI", Path.Combine(Program.BASE_DIR, @"BIN\GI.exe"));
            }
            else
            {
                bw.ReportProgress(0, "Instalacao estacao: atalho do GI nao criado.");
            }

            bw.ReportProgress(0, "Tudo pronto.");
        }

        static void VerificarAdmin()
        {
            var id = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(id);
            if (!principal.IsInRole(WindowsBuiltInRole.Administrator))
                throw new InvalidOperationException("Execute este instalador como administrador.");
        }

        static void ExecutarEAguardar(string caminho, BackgroundWorker bw)
        {
            if (!File.Exists(caminho))
            {
                bw.ReportProgress(0, "AVISO: nao encontrei \"" + caminho + "\". Pulei esta etapa.");
                return;
            }
            var psi = new ProcessStartInfo(caminho) { UseShellExecute = true };
            using (var p = Process.Start(psi))
            {
                p.WaitForExit();
            }
        }

        // 

        static bool ExecutarOculto(string arquivo, string argumentos, string pastaTrabalho, int timeoutMs = 20000)
        {
            var psi = new ProcessStartInfo(arquivo, argumentos)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true
            };
            if (!string.IsNullOrEmpty(pastaTrabalho)) psi.WorkingDirectory = pastaTrabalho;

            using (var p = Process.Start(psi))
            {
                try { p.StandardInput.Close(); } catch { } 

                if (p.WaitForExit(timeoutMs))
                    return true;

                try { p.Kill(); } catch { }
                return false;
            }
        }

        static void RegistrarDll(string caminho)
        {
            if (!File.Exists(caminho)) return;
            string pasta = Path.GetDirectoryName(caminho);
            string regsvr = Path.Combine(pasta ?? "", "regsvr32.exe");
            if (!File.Exists(regsvr)) regsvr = "regsvr32.exe";
            ExecutarOculto(regsvr, "/s \"" + caminho + "\"", null);
        }

        static void CopiarArquivo(string origem, string destino, BackgroundWorker bw)
        {
            if (!File.Exists(origem))
            {
                bw.ReportProgress(0, "AVISO: nao encontrei \"" + origem + "\". Pulei esta copia.");
                return;
            }
            string pastaDestino = Path.GetDirectoryName(destino);
            if (!string.IsNullOrEmpty(pastaDestino)) Directory.CreateDirectory(pastaDestino);
            File.Copy(origem, destino, true);
        }

        static void CopiarPasta(string origem, string destino, BackgroundWorker bw)
        {
            if (!Directory.Exists(origem))
            {
                bw.ReportProgress(0, "AVISO: nao encontrei a pasta \"" + origem + "\". Pulei esta copia.");
                return;
            }
            Directory.CreateDirectory(destino);
            foreach (string arq in Directory.GetFiles(origem))
                File.Copy(arq, Path.Combine(destino, Path.GetFileName(arq)), true);
        }

        // 
        // 
        static void CriarAtalho(string nome, string alvo)
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string caminhoLnk = Path.Combine(desktop, nome + ".lnk");

            Type tipoShell = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(tipoShell);
            try
            {
                object atalho = tipoShell.InvokeMember(
                    "CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { caminhoLnk });
                Type tipoAtalho = atalho.GetType();

                tipoAtalho.InvokeMember("TargetPath", BindingFlags.SetProperty, null, atalho, new object[] { alvo });

                string pastaAlvo = Path.GetDirectoryName(alvo);
                if (!string.IsNullOrEmpty(pastaAlvo))
                    tipoAtalho.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, atalho, new object[] { pastaAlvo });

                tipoAtalho.InvokeMember("Save", BindingFlags.InvokeMethod, null, atalho, null);
                Marshal.ReleaseComObject(atalho);
            }
            finally
            {
                Marshal.ReleaseComObject(shell);
            }
        }
    }
}
