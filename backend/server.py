"""デスクトップマスコット用のローカル会話サーバー。外部プロセスの寿命は管理しない。"""
import argparse
import asyncio
from dataclasses import dataclass
import json
import logging
from pathlib import Path

from aiohttp import ClientError, ClientSession, ClientTimeout, web
from yarl import URL


DEFAULT_CONFIG = Path(__file__).with_name("config.json")
LOOPBACK = "127.0.0.1"
MAX_BODY = 64 * 1024
MAX_REPLY = 256 * 1024
LOG = logging.getLogger("mascot.backend")


@dataclass(frozen=True)
class Config:
    listen_port: int
    llama_url: str
    model: str
    system: str
    temperature: float
    top_p: float
    max_tokens: int
    timeout_seconds: float
    max_prompt_chars: int
    log_level: str

    def __post_init__(self):
        for key, low, high, types in (
            ("listen_port", 1, 65535, (int,)),
            ("temperature", 0, 2, (int, float)),
            ("top_p", 0.001, 1, (int, float)),
            ("max_tokens", 1, 8192, (int,)),
            ("timeout_seconds", 0.05, 600, (int, float)),
            ("max_prompt_chars", 1, 4096, (int,)),
        ):
            value = getattr(self, key)
            if type(value) not in types or not low <= value <= high:
                raise ValueError(f"{key} の範囲は {low}～{high} です")
        if not isinstance(self.model, str) or not self.model.strip() or len(self.model) > 256:
            raise ValueError("model は1～256文字で指定してください")
        if not isinstance(self.system, str) or len(self.system) > 4096:
            raise ValueError("system は4096文字以内で指定してください")
        if self.log_level not in ("DEBUG", "INFO", "WARNING", "ERROR"):
            raise ValueError("log_level が不正です")
        url = URL(self.llama_url)
        if (url.scheme != "http" or url.raw_host != LOOPBACK or url.user is not None
                or url.password is not None or url.query_string or url.fragment
                or not url.port or url.port == self.listen_port or url.path == "/"):
            raise ValueError("llama_url は別ポートの http://127.0.0.1:ポート/パス を指定してください")


def load_config(path=DEFAULT_CONFIG):
    return Config(**json.loads(path.read_text(encoding="utf-8-sig")))


def failure(status, message):
    LOG.warning("HTTP %d %s", status, message)
    return web.json_response({"error": message}, status=status)


async def generate(config, prompt):
    messages = []
    if config.system:
        messages.append({"role": "system", "content": config.system})
    messages.append({"role": "user", "content": prompt})
    payload = dict(model=config.model, messages=messages, stream=False,
                   temperature=config.temperature, top_p=config.top_p,
                   max_tokens=config.max_tokens)
    # リクエスト単位で接続を所有し、取消・期限超過でも上流のソケットを閉じる。
    timeout = ClientTimeout(total=config.timeout_seconds, connect=min(5, config.timeout_seconds))
    async with asyncio.timeout(config.timeout_seconds):
        async with ClientSession(timeout=timeout, trust_env=False, auto_decompress=False,
                                 headers={"Accept-Encoding": "identity"}) as client:
            async with client.post(config.llama_url, json=payload, allow_redirects=False) as response:
                if response.status != 200:
                    LOG.warning("llama.cpp HTTP %d", response.status)
                    if response.status in (429, 503):
                        return failure(503, "モデルを読み込み中、または混雑しています。")
                    return failure(502, "llama.cpp が要求を拒否しました。モデルや入力長をご確認ください。")
                if response.content_type != "application/json":
                    raise ValueError("形式")
                body = bytearray()
                async for block in response.content.iter_chunked(8192):
                    if len(body) + len(block) > MAX_REPLY:
                        raise ValueError("応答サイズ")
                    body.extend(block)
    text = json.loads(body.decode("utf-8"))["choices"][0]["message"]["content"]
    if not isinstance(text, str) or not text.strip() or len(text) > 16384:
        raise ValueError("応答本文")
    text.encode("utf-8")
    LOG.info("会話完了")
    return web.json_response({"text": text.strip()})


def create_app(config):
    app = web.Application(client_max_size=MAX_BODY, handler_args={"auto_decompress": False})
    busy = False

    async def chat(request):
        nonlocal busy
        if (request.host.split(":")[0] != LOOPBACK or "Origin" in request.headers
                or "Sec-Fetch-Site" in request.headers):
            return failure(403, "ローカルアプリ専用です。")
        if request.content_type != "application/json" or "Content-Encoding" in request.headers:
            return failure(415, "非圧縮の JSON を送信してください。")
        try:
            async with asyncio.timeout(5):
                data = json.loads((await request.read()).decode("utf-8"))
            if not isinstance(data, dict) or set(data) != {"prompt"}:
                raise ValueError()
            prompt = data["prompt"]
            if not isinstance(prompt, str) or not prompt.strip():
                raise ValueError()
            if len(prompt) > config.max_prompt_chars:
                return failure(413, f"入力は {config.max_prompt_chars} 文字以内です。")
            prompt.encode("utf-8")
        except web.HTTPRequestEntityTooLarge:
            return failure(413, "入力データが大きすぎます。")
        except TimeoutError:
            return failure(408, "入力の受信期限を超えました。")
        except (ValueError, RecursionError):
            return failure(400, "prompt に空でない文字列を指定してください。")
        if busy:
            return failure(429, "会話の処理中です。少し待ってから再度お試しください。")
        busy = True
        try:
            return await generate(config, prompt)
        except asyncio.CancelledError:
            LOG.info("切断または終了のため会話を取り消しました")
            raise
        except TimeoutError:
            return failure(504, "llama.cpp の応答が制限時間を超えました。")
        except (ClientError, OSError):
            return failure(503, "llama.cpp と通信できません。起動状態と接続先をご確認ください。")
        except (ValueError, KeyError, IndexError, TypeError, RecursionError):
            return failure(502, "llama.cpp の応答形式またはサイズが不正です。")
        finally:
            busy = False

    app.router.add_post("/chat", chat)
    return app


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--config", type=Path, default=DEFAULT_CONFIG)
    try:
        cfg = load_config(parser.parse_args().config)
    except (ValueError, TypeError, OSError) as err:
        parser.error(f"設定の読み込みに失敗しました。{err}")
    logging.basicConfig(level=cfg.log_level, format="%(asctime)s %(levelname)s %(message)s")
    web.run_app(create_app(cfg), host=LOOPBACK, port=cfg.listen_port, access_log=None,
                handler_cancellation=True, shutdown_timeout=1)
