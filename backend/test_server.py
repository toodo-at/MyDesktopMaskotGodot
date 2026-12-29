"""ループバック上で HTTP 両区間を検証する。モデル・固定ポートは不要。"""
import asyncio
from contextlib import suppress
from dataclasses import replace
import unittest

from aiohttp import web
from aiohttp.test_utils import TestClient, TestServer

from server import create_app, load_config, MAX_BODY, MAX_REPLY


class ConversationTests(unittest.IsolatedAsyncioTestCase):
    async def asyncSetUp(self):
        self.entered = asyncio.Event()
        self.stopped = asyncio.Event()
        self.received = []

        async def llama(request):
            payload = await request.json()
            self.received.append(payload)
            prompt = payload["messages"][-1]["content"]
            if prompt == "遅延":
                self.entered.set()
                try:
                    await asyncio.sleep(10)
                finally:
                    self.stopped.set()
            if prompt == "混雑":
                return web.Response(status=503)
            if prompt == "転送":
                raise web.HTTPFound("/forbidden")
            if prompt == "破損":
                return web.Response(text="{", content_type="application/json")
            if prompt == "巨大":
                return web.json_response("a" * MAX_REPLY)
            if prompt == "空":
                return web.json_response({"choices": []})
            return web.json_response({"choices": [{"message": {"content": "回答"}}]})

        app = web.Application()
        app.router.add_post("/v1/chat/completions", llama)
        self.upstream = TestServer(app)
        await self.upstream.start_server()
        self.addAsyncCleanup(self.upstream.close)
        self.cfg = replace(load_config(), llama_url=str(self.upstream.make_url("/v1/chat/completions")),
                           timeout_seconds=0.8 if self._testMethodName == "test_timeout" else 5)
        self.client = TestClient(TestServer(create_app(self.cfg)))
        await self.client.start_server()
        self.addAsyncCleanup(self.client.close)

    async def send(self, prompt="質問", expected=200, **options):
        async with self.client.post("/chat", json={"prompt": prompt}, **options) as response:
            self.assertEqual(response.status, expected)
            reply = await response.json()
            if expected == 200:
                self.assertEqual(reply, {"text": "回答"})
            else:
                self.assertTrue(reply["error"])

    async def test_parameters(self):
        await self.send()
        self.assertEqual(self.received, [dict(
            messages=[{"role": "system", "content": self.cfg.system},
                      {"role": "user", "content": "質問"}],
            model=self.cfg.model, temperature=self.cfg.temperature, top_p=self.cfg.top_p,
            stream=False, max_tokens=self.cfg.max_tokens)])

    async def test_reject_invalid(self):
        for bad in ("", " ", True, [], None, "\ud800"):
            await self.send(bad, 400)
        await self.send("a" * 4097, 413)
        await self.send("a" * (MAX_BODY + 1), 413)
        await self.send(expected=415, headers={"Content-Encoding": "gzip"})
        await self.send(expected=403, headers={"Origin": "https://example.org"})
        await self.send(expected=403, headers={"Host": "example.org"})
        async with self.client.post("/chat", data="{}") as response:
            self.assertEqual(response.status, 415)
        self.assertEqual(self.received, [])

    async def test_invalid_reply(self):
        for bad in ("破損", "巨大", "転送", "空"):
            await self.send(bad, 502)
        await self.send("混雑", 503)

    async def test_unavailable(self):
        await self.upstream.close()
        await self.send(expected=503)

    async def test_timeout(self):
        await self.send("遅延", 504)
        await asyncio.wait_for(self.stopped.wait(), 2)
        await self.send()

    async def test_disconnect_cancels_upstream_and_releases_slot(self):
        task = asyncio.create_task(self.send("遅延"))
        await asyncio.wait_for(self.entered.wait(), 2)
        await self.send(expected=429)
        task.cancel()
        with suppress(asyncio.CancelledError):
            await task
        await asyncio.wait_for(self.stopped.wait(), 0.5)
        await self.send()

    def test_settings(self):
        for url in ("https://example.org", "http://127.0.0.1:8765/chat",
                    "http://127.0.0.1@remote.example/test", "http://localhost:8080/test"):
            with self.assertRaises(ValueError):
                replace(self.cfg, llama_url=url)
        for bad in (True, float("nan"), 0, 900, "abc"):
            with self.assertRaises(ValueError):
                replace(self.cfg, timeout_seconds=bad)


if __name__ == "__main__":
    unittest.main()
