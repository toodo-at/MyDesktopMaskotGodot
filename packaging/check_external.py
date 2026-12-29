"""配布版の起動前からある模擬上流が、アプリ終了後も応答することを確認する。"""
import asyncio
from pathlib import Path
import sys
from aiohttp import ClientSession, web

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "backend"))
from mock_llama import mock_app


async def check(folder):
    if not (folder / "local/AliciaSolid.vrm").is_file():
        raise RuntimeError("検証用 VRM が必要です")
    runner = web.AppRunner(mock_app("ok"))
    await runner.setup()
    try:
        await web.TCPSite(runner, "127.0.0.1", 8080).start()
        launcher = await asyncio.create_subprocess_exec(str(folder / "MascotLauncher.exe"), "--smoke")
        if await asyncio.wait_for(launcher.wait(), 90):
            raise RuntimeError("ランチャー異常終了")
        async with ClientSession() as client:
            async with client.post("http://127.0.0.1:8080/v1/chat/completions",
                                   json={"messages": [{"content": "終了後"}]}) as response:
                data = await response.json()
                if "終了後" not in data["choices"][0]["message"]["content"]:
                    raise RuntimeError("外部プロセスの応答異常")
        print("外部サーバー維持 OK")
    finally:
        await runner.cleanup()


if __name__ == "__main__":
    asyncio.run(check(Path(sys.argv[1]).resolve()))
