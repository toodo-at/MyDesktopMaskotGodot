"""実モデルなしの手動確認用。ポートが競合する場合は起動せず終了する。"""
import argparse
import asyncio

from aiohttp import web


def mock_app(mode):
    async def answer(request):
        data = await request.json()
        if mode == "slow":
            await asyncio.sleep(60)
        if mode == "broken":
            return web.json_response({"choices": []})
        if mode == "busy":
            return web.json_response({"error": "busy"}, status=503)
        text = "【模擬応答】受け取りました。\n" + data["messages"][-1]["content"]
        return web.json_response({"choices": [{"message": {"role": "assistant", "content": text}}]})

    app = web.Application()
    app.router.add_post("/v1/chat/completions", answer)
    return app


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--mode", choices=("ok", "slow", "broken", "busy"), default="ok")
    parser.add_argument("--port", type=int, default=8080)
    args = parser.parse_args()
    web.run_app(mock_app(args.mode), host="127.0.0.1", port=args.port,
                handler_cancellation=True, access_log=None, shutdown_timeout=1)
