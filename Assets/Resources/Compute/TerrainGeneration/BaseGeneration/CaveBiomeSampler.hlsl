struct RNode4{
    float minCorner[4];
    float maxCorner[4];
    int biome;
};

StructuredBuffer<RNode4> _BiomeCaveTree;

float GetBiomeHeight(float actualHeight, float terrainHeight, float waterHeight, float heightFalloff) {
    float heightDistance = actualHeight >= terrainHeight
        ? abs(actualHeight - waterHeight)
        : terrainHeight - actualHeight;
    return 1.0f - exp(-heightDistance / heightFalloff);
}

bool contains(RNode4 node, float mapData[4]){
    for (int i = 0; i < 4; i++)
    {
        if (mapData[i] < node.minCorner[i] || mapData[i] > node.maxCorner[i])
            return false;
    }
    return true;
}

//No recursion
int GetBiome(float mapData[4], int offset){

    uint curInd = 1;
    uint checkedChild = 0; //0<-unvisited, 1<-visited first child, 2 <- fully visited

    //    if not found     if biome is found
    while(curInd > 0 && _BiomeCaveTree[curInd - 1 + offset].biome < 0){

        if(checkedChild == 2){
            checkedChild = curInd % 2 + 1;
            curInd = floor(curInd / 2);
        }
        else if(checkedChild == 0){
            if(contains(_BiomeCaveTree[curInd * 2 - 1 + offset], mapData)){
                curInd = curInd * 2;
                checkedChild = 0;
            }
            else
                checkedChild = 1;
        }
        else{
            if(contains(_BiomeCaveTree[curInd * 2 + offset], mapData)){
                curInd = curInd * 2 + 1;
                checkedChild = 0;
            }
            else
                checkedChild = 2;
        }
    };
    return abs(_BiomeCaveTree[max((int)curInd - 1, 0) + offset].biome) - 1;
}


