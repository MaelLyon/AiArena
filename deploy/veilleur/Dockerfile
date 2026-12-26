# syntax=docker/dockerfile:1
# Built from the root of the repository (see deploy/docker-compose.prod.yml): the signals are the game's.
FROM python:3.13-slim
WORKDIR /app/deploy/veilleur
COPY deploy/veilleur/requirements.txt ./
RUN pip install --no-cache-dir -r requirements.txt
# Awaike, at a fixed version: change the commit to follow it.
ADD https://github.com/MaelLyon/Awaike.git#55cafde28c5f371a60aff2e389e0898f4dc86209 /awaike
COPY src/AiArena.Games.Werewolf/signals.json /app/src/AiArena.Games.Werewolf/signals.json
COPY deploy/veilleur/veilleur.py ./
# Trained once here, not at each start: the VPS has a single processor.
RUN python -B veilleur.py --awaike /awaike --network /app/network.npz --train-only
USER nobody
EXPOSE 8787
CMD ["python", "-B", "veilleur.py", "--awaike", "/awaike", "--network", "/app/network.npz", "--host", "0.0.0.0"]
