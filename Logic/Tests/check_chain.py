"""C# クライアントから実際の Python 中継と模擬上流までをテスト専用ポートで結びます。"""
import asyncio
from dataclasses import replace
from pathlib import Path
import sys

from aiohttp.test_utils import TestServer

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parents[1] / "backend"))
from mock_llama import mock_app
from server import create_app, load_config


async def main():
    async with TestServer(mock_app("ok")) as upstream:
        config = replace(load_config(), llama_url=str(upstream.make_url("/v1/chat/completions")))
        async with TestServer(create_app(config), handler_cancellation=True) as api:
            child = await asyncio.create_subprocess_exec(
                "dotnet", "run", "--project", str(HERE / "LogicChecks.csproj"), "--",
                str(api.make_url("/chat")), *sys.argv[1:]
            )
            return await child.wait()


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
