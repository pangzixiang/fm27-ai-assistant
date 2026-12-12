FROM debian:bookworm-slim
WORKDIR /app
COPY target/aarch64-unknown-linux-gnu/release/fm-career ./
COPY web/index.html ./web/
COPY web/build/main.js web/build/main.css ./web/build/
USER 10000:10000
CMD ["./fm-career"]
