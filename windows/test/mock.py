# 测试用的假 DeepSeek 服务器：先发一个「正在搜索」事件，再流式吐出回答、来源。
import json, sys, time
from http.server import BaseHTTPRequestHandler, HTTPServer

PORT = int(sys.argv[1]) if len(sys.argv) > 1 else 8765
TEXTS = [
    "你要找的是贾雷德·戴蒙德的《枪炮、病菌与钢铁》，目前常见的中文版是中信出版社 2022 年的新译本。",
    "可以看这个当当页面，是中信版单本：https://product.dangdang.com/12352667696.html 。注意核对 ISBN，别买成套装。",
]
N = [0]

class H(BaseHTTPRequestHandler):
    def send(self, obj):
        self.wfile.write(("data: " + json.dumps(obj, ensure_ascii=False) + "\n\n").encode("utf-8"))
        self.wfile.flush()

    def do_POST(self):
        req = json.loads(self.rfile.read(int(self.headers.get("Content-Length", 0))).decode("utf-8"))
        print("REQ", json.dumps({
            "tools": req.get("tools"), "model": req.get("model"), "thinking": req.get("thinking"),
            "roles": [m["role"] for m in req["messages"]],
            "passback_calls": ["server_tool_calls" in m for m in req["messages"] if m["role"] == "assistant"],
            "user": req["messages"][-1]["content"],
        }, ensure_ascii=True), flush=True)
        text = TEXTS[min(N[0], len(TEXTS) - 1)]; N[0] += 1
        self.send_response(200); self.send_header("Content-Type", "text/event-stream"); self.end_headers()
        call = {"index": 0, "id": "srvtoolu_s_00_x", "type": "deepseek_web_search", "kind": "search",
                "action": {"type": "search", "queries": ["枪炮病菌与钢铁 中文版"]}}
        self.send({"choices": [{"index": 0, "delta": {"role": "assistant", "content": ""},
                                "server_tool_event": {"type": "call_started", "step": 0, "call": call}}]})
        time.sleep(0.5)
        for i in range(0, len(text), 6):
            self.send({"choices": [{"index": 0, "delta": {"content": text[i:i + 6]}}]}); time.sleep(0.02)
        ann = [
            {"type": "url_citation", "url_citation": {"url": "https://book.douban.com/subject/35669155/", "title": "枪炮、病菌与钢铁 (豆瓣)", "start_index": 0, "end_index": 10}},
            {"type": "url_citation", "url_citation": {"url": "javascript:alert(1)", "title": "不该出现", "start_index": 0, "end_index": 1}},
        ]
        self.send({"choices": [{"index": 0, "delta": {"content": "", "annotations": ann,
                   "server_tool_calls": [{"index": 0, "calls": [dict(call, status="completed", sources=[])]}]},
                   "finish_reason": "stop"}]})
        self.wfile.write(b"data: [DONE]\n\n"); self.wfile.flush()

    def log_message(self, *a):
        pass

HTTPServer(("127.0.0.1", PORT), H).serve_forever()
