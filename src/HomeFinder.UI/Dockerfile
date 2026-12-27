FROM node:26-alpine AS builder

WORKDIR /app

COPY src/HomeFinder.UI/package.json src/HomeFinder.UI/pnpm-lock.yaml ./
RUN npm install --global pnpm@10.8.1 && pnpm install --frozen-lockfile

COPY src/HomeFinder.UI/ .
RUN pnpm run build

FROM nginx:1.30.9-alpine AS final

COPY --chmod=644 src/HomeFinder.UI/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=builder /app/dist /usr/share/nginx/html
COPY --chmod=644 src/HomeFinder.UI/runtime-env.sh /usr/local/bin/runtime-env.sh

# PID と一時ファイルは nginx のキャッシュ領域に置き、配信ファイルの変更は env.js に限定する。
RUN sed -i 's/\r$//' /usr/local/bin/runtime-env.sh \
    && sed -i '/^user /d; s|^pid .*;|pid /var/cache/nginx/nginx.pid;|' /etc/nginx/nginx.conf \
    && chown nginx:nginx /var/cache/nginx /usr/share/nginx/html/env.js

EXPOSE 80
USER nginx
CMD ["/bin/sh", "/usr/local/bin/runtime-env.sh"]
