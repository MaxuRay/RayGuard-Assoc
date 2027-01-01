using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

namespace GuardDesktop
{
    internal sealed class FamilyAiConfig
    {
        public bool Enabled;
        public string Provider="", BaseUrl="", Model="", ApiKey="", Effort="high";
        public bool Thinking;
        public static FamilyAiConfig Load() { return AiAccess.Current; }
        public bool Ready
        {
            get { return Enabled && ApiKey.Length > 0; }
        }
    }

    internal static class TidyAi
    {
        private const string SystemPrompt =
            "你是 Windows 文件整理顾问。根据匿名编号、类别、规模和风险提示，用中文给出结论、逐项判断、风险和建议。"+
            "按编号引用。未提供名称与路径，禁止猜测，不确定时提示人工核对。不得仅凭摘要建议直接删除。";

        private static string Esc(string s)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder(s.Length + 64);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.ToString();
        }

        internal static string Endpoint(string baseUrl)
        {
            string u = (baseUrl ?? "").Trim();
            Uri parsed;
            if(!Uri.TryCreate(u,UriKind.Absolute,out parsed) || parsed.Scheme!=Uri.UriSchemeHttps ||
               parsed.UserInfo!="" || parsed.Query!="" || parsed.Fragment!="" || u.IndexOf('\\')>=0 ||
               u.IndexOfAny(new[]{'\r','\n','\t',' '})>=0)
                throw new ArgumentException("请填写不含账户、参数或片段的 HTTPS 服务地址。");
            u = u.TrimEnd('/');
            if (u.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)) return u;
            string last = u.Substring(u.LastIndexOf('/') + 1);
            if (System.Text.RegularExpressions.Regex.IsMatch(last, @"^v\d+$")) return u + "/chat/completions";
            return u + "/v1/chat/completions";
        }

        internal static string PrepareRequest(FamilyAiConfig cfg,string digest)
        {
                StringBuilder body = new StringBuilder();
                body.Append("{\"model\":\"").Append(Esc(cfg.Model)).Append("\",");
                body.Append("\"temperature\":0.2,\"max_tokens\":1600,");
                if (cfg.Provider == "deepseek")
                {
                    body.Append("\"thinking\":{\"type\":\"").Append(cfg.Thinking ? "enabled" : "disabled").Append("\"},");
                    if (cfg.Thinking) body.Append("\"reasoning_effort\":\"").Append(Esc(cfg.Effort)).Append("\",");
                }
                body.Append("\"stream\":false,\"messages\":[");
                body.Append("{\"role\":\"system\",\"content\":\"").Append(Esc(SystemPrompt)).Append("\"},");
                body.Append("{\"role\":\"user\",\"content\":\"").Append(Esc(digest)).Append("\"}");
                body.Append("]}");

                return body.ToString();
        }
        internal static string Destination(FamilyAiConfig cfg)
        {
            var endpoint=new Uri(Endpoint(cfg.BaseUrl));
            if(!String.IsNullOrEmpty(endpoint.UserInfo))throw new InvalidOperationException("请移除地址中的账户信息");
            return endpoint.AbsoluteUri;
        }
        internal static string Confirm(string body,Func<string,bool> review)
        {
            return review(body) ? body : null;
        }

        internal static string SendApproved(FamilyAiConfig cfg, string approvedBody, out string error)
        {
            error = "";
            if (String.IsNullOrEmpty(approvedBody)) { error="已取消"; return null; }
            if (!cfg.Ready)
            {
                error = "请先在设置中填写自己的 AI 服务和密钥。";
                return null;
            }
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(Endpoint(cfg.BaseUrl));
                req.AllowAutoRedirect=false;
                req.Method = "POST";
                req.ContentType = "application/json; charset=utf-8";
                req.Accept = "application/json";
                req.Timeout = 120000;
                req.ReadWriteTimeout = 120000;
                req.UserAgent = "RayGuard-Assoc/"+RayGuardAssoc.ReleaseLog.Version;
                req.Headers.Add("Authorization", "Bearer " + cfg.ApiKey);
                byte[] data = Encoding.UTF8.GetBytes(approvedBody);
                req.ContentLength = data.Length;
                using (Stream s = req.GetRequestStream()) s.Write(data, 0, data.Length);
                string json;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        var buffer=new char[1048577];int size=sr.ReadBlock(buffer,0,buffer.Length);
                        if(size==buffer.Length)throw new InvalidDataException("AI 响应过长。");
                        json=new String(buffer,0,size);
                    }
                string content = ExtractContent(json);
                if (string.IsNullOrEmpty(content))
                {
                    error = "AI 返回为空或格式异常";
                    return null;
                }
                return content;
            }
            catch (WebException we)
            {
                HttpWebResponse r = we.Response as HttpWebResponse;
                if (r != null)
                {
                    int code = (int)r.StatusCode;
                    string hint = code == 401 || code == 403 ? "API Key 无效或无权限"
                        : code == 402 ? "账户余额不足"
                        : code == 429 ? "请求过于频繁"
                        : code >= 500 ? "服务端错误" : "请求被拒绝";
                    error = hint + "（HTTP " + code + "）";
                }
                else
                {
                    error = we.Status == WebExceptionStatus.Timeout ? "请求超时" : "网络失败：" + we.Message;
                }
                return null;
            }
            catch (Exception ex)
            {
                error = "未能处理响应，请核对接口与模型。"+ex.GetType().Name;
                return null;
            }
        }

        public sealed class Chat { public Choice[] choices{get;set;} }
        public sealed class Choice { public Answer message{get;set;} }
        public sealed class Answer { public string content{get;set;} }
        internal static string ExtractContent(string json)
        {
            if(String.IsNullOrEmpty(json))return null;
            var data=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Chat>(json);
            if(data==null || data.choices==null || data.choices.Length==0 || data.choices[0]==null || data.choices[0].message==null)return null;
            return data.choices[0].message.content;
        }
    }

    /// <summary>AI 结果查看窗口。</summary>
    internal class TidyAiForm : Form
    {
        public TidyAiForm(string title, string markdown)
        {
            Text = title;
            ClientSize = new Size(760, 620);
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(560, 420);
            Font = new Font("Microsoft YaHei UI", 9F);

            RichTextBox box = new RichTextBox();
            box.Dock = DockStyle.Fill;
            box.ReadOnly = true;
            box.BorderStyle = BorderStyle.None;
            box.Font = new Font("Microsoft YaHei UI", 10F);
            box.BackColor = Color.FromArgb(255, 255, 255);
            box.Text = markdown;
            box.WordWrap = true;
            Controls.Add(box);

            Panel bar = new Panel();
            bar.Dock = DockStyle.Bottom;
            bar.Height = 46;
            bar.Padding = new Padding(8, 8, 8, 8);
            Controls.Add(bar);

            Button copy = new Button();
            copy.Text = "复制全文";
            copy.Size = new Size(90, 28);
            copy.Dock = DockStyle.Right;
            copy.Click += delegate
            {
                FamilyClipboard.CopyButton(copy,box.Text);
            };
            bar.Controls.Add(copy);

            Button close = new Button();
            close.Text = "关闭";
            close.Size = new Size(80, 28);
            close.Dock = DockStyle.Right;
            close.Click += delegate { Close(); };
            bar.Controls.Add(close);

            Label tip = new Label();
            tip.Text = "由所选 AI 服务生成，仅供参考。删除和移动仍需核对清单。";
            tip.Dock = DockStyle.Fill;
            tip.TextAlign = ContentAlignment.MiddleLeft;
            tip.ForeColor = Color.FromArgb(120, 120, 120);
            bar.Controls.Add(tip);
        }
    }
}
