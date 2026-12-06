# -*- coding: utf-8 -*-
import json
import urllib.request

URL = "http://127.0.0.1:8765/mcp"


def post(body, session=None):
    data = json.dumps(body, ensure_ascii=False).encode("utf-8")
    req = urllib.request.Request(URL, data=data, method="POST")
    req.add_header("Content-Type", "application/json; charset=utf-8")
    req.add_header("Accept", "application/json, text/event-stream")
    if session:
        req.add_header("Mcp-Session-Id", session)
    with urllib.request.urlopen(req, timeout=60) as resp:
        sid = resp.headers.get("Mcp-Session-Id")
        raw = resp.read()
    if not raw:
        return sid, None
    return sid, json.loads(raw.decode("utf-8"))


session, _ = post({
    "jsonrpc": "2.0",
    "id": 1,
    "method": "initialize",
    "params": {
        "protocolVersion": "2025-03-26",
        "capabilities": {},
        "clientInfo": {"name": "geo-probe", "version": "1"},
    },
})
post({"jsonrpc": "2.0", "method": "notifications/initialized"}, session)

nid = 1


def tool(name, args):
    global nid
    nid += 1
    _, msg = post({
        "jsonrpc": "2.0",
        "id": nid,
        "method": "tools/call",
        "params": {"name": name, "arguments": args},
    }, session)
    result = msg["result"]
    text = result["content"][0]["text"]
    print(name, "ERR" if result.get("isError") else "OK")
    print(text[:2000])
    return None if result.get("isError") else json.loads(text)


names = tool("tools/list", {}) if False else None
listed = tool("zulu_list_objects", {"layer": "TP519-Nord", "typeId": 2})
if not listed:
    raise SystemExit(1)
first = listed["objects"][0]
print("sample", first.get("name"), first["sys"])
tool("zulu_get_geo", {"layer": "TP519-Nord", "sys": first["sys"]})
# a section too, if any
sections = tool("zulu_list_objects", {"layer": "TP519-Nord", "typeId": 6})
if sections and sections["objects"]:
    tool("zulu_get_geo", {"layer": "TP519-Nord", "sys": sections["objects"][0]["sys"]})
